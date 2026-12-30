using System.Diagnostics;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Sockets;
using System.Net;
using Chordly.Tests.Support;

namespace Chordly.Tests.Hosting;

/// <summary>
/// Runs the real server binary as a child process, which is the only way to run <c>Program.cs</c>. The coverage run follows the
/// child processes, so these also count towards its figure. No test here contacts Discord: the start-up check is skipped and the
/// presence is off.
/// </summary>
public class ProgramTests
{
    private static ProcessStartInfo Start(string[] args, Action<IDictionary<string, string?>>? environment = null, bool stdin = false)
    {
        ProcessStartInfo start = new("dotnet") { RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = stdin, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Chordly.dll"));
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("DISCORD_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("MCP_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }

        start.Environment["CHORDLY_DISCORD_TOKEN"] = FakeDiscordHandler.Token;
        start.Environment["CHORDLY_PRESENCE_ENABLED"] = "false";
        environment?.Invoke(start.Environment);
        return start;
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(string[] args, Action<IDictionary<string, string?>>? environment = null)
    {
        using var process = Process.Start(Start(args, environment))!;
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output, await error);
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    /// <summary>Ends a child that is still running, so a failed or timed-out test never leaves a server behind.</summary>
    private static void KillIfRunning(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
    }

    [Fact]
    public async Task The_permission_dump_prints_json_and_exits()
    {
        var (exit, output, _) = await RunAsync(["--print-tool-permissions"]);

        Assert.Equal(0, exit);
        using var json = System.Text.Json.JsonDocument.Parse(output);
        Assert.Equal(ExpectedTools.Count, json.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task The_client_config_flag_prints_settings_without_the_token_and_exits()
    {
        var (exit, output, error) = await RunAsync(["--client-config", "claude-desktop", "--tool-groups", "Messages"]);

        Assert.Equal(0, exit);
        using var json = System.Text.Json.JsonDocument.Parse(output);
        var environment = json.RootElement.GetProperty("mcpServers").GetProperty("chordly").GetProperty("env");
        Assert.Equal("Messages", environment.GetProperty("CHORDLY_TOOL_GROUPS").GetString());
        Assert.DoesNotContain(FakeDiscordHandler.Token, output + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Printed_settings_keep_characters_outside_ascii()
    {
        const string Activity = "Watching the caf\u00E9 \U0001F389";

        var (exit, output, _) = await RunAsync(["--client-config", "codex"], env => env["CHORDLY_PRESENCE_ACTIVITY"] = Activity);

        Assert.Equal(0, exit);
        Assert.Contains($"CHORDLY_PRESENCE_ACTIVITY = \"{Activity}\"", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_in_the_hosts_own_form_are_printed_too()
    {
        var (exit, output, _) = await RunAsync(
            ["--client-config", "codex", "--Discord:Preview=true"], env => env["Discord__Tools__ReadOnly"] = "true");

        Assert.Equal(0, exit);
        Assert.Contains("Discord__Preview = \"true\"", output, StringComparison.Ordinal);
        Assert.Contains("Discord__Tools__ReadOnly = \"true\"", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_option_without_a_value_does_not_hide_the_one_after_it()
    {
        var (exit, output, _) = await RunAsync(["--client-config", "codex", "--readonly", "--Discord:Preview=true"]);

        Assert.Equal(0, exit);
        Assert.Contains("CHORDLY_READONLY = \"true\"", output, StringComparison.Ordinal);
        Assert.Contains("Discord__Preview = \"true\"", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new object[] { new[] { "-v=1" } })]
    [InlineData(new object[] { new[] { "--transport", "http", "-v=1" } })]
    [InlineData(new object[] { new[] { "--client-config", "codex", "-v=1" } })]
    [InlineData(new object[] { new[] { "--doctor", "-v=1" } })]
    [InlineData(new object[] { new[] { "--persona-file=", "-v=1" } })]
    [InlineData(new object[] { new[] { "--client-config", "codex", "--urls", "--bot-bio", "-v=1" } })]
    [InlineData(new object[] { new[] { "--doctor", "--Discord:Preview", "--bot-bio", "-v=1" } })]
    [InlineData(new object[] { new[] { "--client-config", "codex", "--", "--Discord:Preview", "-v=1" } })]
    public async Task An_argument_dotnet_cannot_read_is_reported_not_thrown(string[] args)
    {
        var (exit, _, error) = await RunAsync(args);

        Assert.Equal(2, exit);
        Assert.StartsWith("ERROR: ", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_help_flag_lists_the_options_and_exits_without_printing_a_token()
    {
        var (exit, output, error) = await RunAsync(["--help", "--discord-token", FakeDiscordHandler.Token]);

        Assert.Equal(0, exit);
        Assert.Contains("--discord-token-file", output, StringComparison.Ordinal);
        Assert.Contains("--client-config", output, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.Token, output + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_version_flag_prints_the_version_even_next_to_a_wrong_option()
    {
        var (exit, output, _) = await RunAsync(["--version", "--read-only"]);

        Assert.Equal(0, exit);
        Assert.StartsWith("Chordly ", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_switch_given_twice_starts_the_server_as_usual_instead_of_crashing()
    {
        var (exit, output, error) = await RunAsync(["--version", "false", "--version", "false", "--print-invite"]);

        Assert.Equal(0, exit);
        Assert.Contains($"client_id={FakeDiscordHandler.BotId}", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_misspelled_option_never_has_its_value_printed()
    {
        var (exit, output, error) = await RunAsync(["--discord-tokn", FakeDiscordHandler.Token]);
        var (attachedExit, attachedOutput, attachedError) = await RunAsync([$"--discord-tokn={FakeDiscordHandler.Token}"]);

        Assert.Equal(2, exit);
        Assert.Equal(2, attachedExit);
        Assert.Contains("Unknown option '--discord-tokn'", error, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.Token, output + error + attachedOutput + attachedError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_doctor_reports_a_token_file_it_cannot_read_and_keeps_characters_outside_ascii()
    {
        var (fileExit, fileOutput, _) = await RunAsync(["--doctor"], env =>
        {
            env.Remove("CHORDLY_DISCORD_TOKEN");
            env["CHORDLY_DISCORD_TOKEN_FILE"] = Path.Combine(Path.GetTempPath(), "no-such-secret-" + Guid.NewGuid().ToString("N"));
        });
        var (_, groupOutput, _) = await RunAsync(["--doctor"], env => env["CHORDLY_TOOL_GROUPS"] = "caf\u00E9");

        Assert.Equal(1, fileExit);
        Assert.Contains("PROBLEM  Settings: ", fileOutput, StringComparison.Ordinal);
        Assert.Contains("unknown group 'caf\u00E9'", groupOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_doctor_flag_reports_a_bad_setting_and_exits_with_code_1()
    {
        var (exit, output, _) = await RunAsync(["--doctor", "--discord-guild-id", "my server"]);

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Settings: CHORDLY_DISCORD_GUILD_ID", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_invite_flag_prints_an_invite_link_for_the_token_and_exits()
    {
        var (exit, output, _) = await RunAsync(["--print-invite", "--groups", "Messages", "--guild=123456789012345678", "--commands"]);

        Assert.Equal(0, exit);
        Assert.Contains($"client_id={FakeDiscordHandler.BotId}", output, StringComparison.Ordinal);
        Assert.Contains("guild_id=123456789012345678", output, StringComparison.Ordinal);
        Assert.Contains("applications.commands", output, StringComparison.Ordinal);
        Assert.Contains("Tool groups: Messages;", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_setting_can_be_given_as_an_option_instead_of_an_environment_variable()
    {
        var (exit, output, _) = await RunAsync(["--print-invite", "--discord-token", FakeDiscordHandler.Token], env => env["CHORDLY_DISCORD_TOKEN"] = null);

        Assert.Equal(0, exit);
        Assert.Contains($"client_id={FakeDiscordHandler.BotId}", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_option_that_is_not_a_setting_stops_the_server_instead_of_being_ignored()
    {
        var (exit, _, error) = await RunAsync(["--read-only"]);

        Assert.Equal(2, exit);
        Assert.Contains("Unknown option '--read-only'", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_health_check_flag_fails_when_nothing_is_listening()
    {
        var (exit, _, error) = await RunAsync(["--healthcheck", "--url", $"http://127.0.0.1:{FreePort()}"]);

        Assert.NotEqual(0, exit);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public async Task An_unreadable_secret_file_or_an_unknown_transport_exits_with_a_message_and_code_2()
    {
        var (secretExit, _, secretError) = await RunAsync([], env => env["CHORDLY_DISCORD_TOKEN_FILE"] = Path.Combine(Path.GetTempPath(), "no-such-secret-" + Guid.NewGuid().ToString("N")));
        var (transportExit, _, transportError) = await RunAsync(["--transport", "carrier-pigeon"]);

        Assert.Equal(2, secretExit);
        Assert.Contains("ERROR:", secretError, StringComparison.Ordinal);
        Assert.Equal(2, transportExit);
        Assert.Contains("Unknown transport", transportError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--transport")]
    [InlineData("--url", "--healthcheck", "--url")]
    [InlineData("--tool-groups", "--tool-groups")]
    [InlineData("--print-invite", "--application-id", "123456789012345678", "--groups")]
    [InlineData("--discord-token-file")]
    [InlineData("--client-config", "codex", "--discord-token-file")]
    [InlineData("--doctor", "--discord-token-file")]
    public async Task A_token_given_to_the_wrong_option_is_never_printed(params string[] before)
    {
        const string token = "not-a-real-token.but-long.enough-to-be-one";

        var (exit, output, error) = await RunAsync([.. before, token, "--no-startup-check"]);

        Assert.NotEqual(0, exit);
        Assert.DoesNotContain(token, output + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_safety_option_does_not_turn_the_variable_off()
    {
        var (exit, _, error) = await RunAsync(["--readonly="], env => env["CHORDLY_READONLY"] = "true");

        Assert.Equal(2, exit);
        Assert.Contains("--readonly was given an empty value.", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--persona-file")]
    [InlineData("--bot-nickname")]
    [InlineData("--environment")]
    [InlineData("--client-config", "codex", "--data-dir")]
    [InlineData("--doctor", "--bot-bio")]
    public async Task A_bot_token_in_another_setting_stops_everything_and_is_not_printed(params string[] before)
    {
        var token = Settings.MisplacedTokenTests.Token;

        var (exit, output, error) = await RunAsync([.. before, token, "--no-startup-check"]);

        Assert.Equal(2, exit);
        Assert.Contains("holds what looks like a bot token", error, StringComparison.Ordinal);
        Assert.DoesNotContain(token, output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--persona-file")]
    [InlineData("--doctor", "--persona-file")]
    [InlineData("--client-config", "codex", "--persona-file")]
    [InlineData("--client-config", "codex", "--bot-avatar-path")]
    public async Task A_token_without_a_shape_given_as_a_path_is_not_printed(params string[] before)
    {
        const string token = "an-http-token-of-thirty-characters";

        var (exit, output, error) = await RunAsync([.. before, token, "--no-startup-check"], env => env["CHORDLY_DISCORD_TOKEN"] = Chordly.Tests.Support.FakeDiscordHandler.Token);

        Assert.NotEqual(0, exit);
        Assert.DoesNotContain(token, output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DOTNET_Discord__Identity__Bio")]
    [InlineData("DOTNET_ENVIRONMENT")]
    [InlineData("Logging__LogLevel__Default")]
    [InlineData("Kestrel__Endpoints__a__Url")]
    [InlineData("DOTNET_CONTENTROOT")]
    [InlineData("ASPNETCORE_CONTENTROOT", "--transport", "http")]
    [InlineData("ASPNETCORE_HTTP_PORTS", "--transport", "http")]
    [InlineData("HTTPS_PORTS", "--transport", "http")]
    [InlineData("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", "--transport", "http")]
    public async Task A_bot_token_the_host_reads_for_itself_stops_the_server_and_is_not_printed(string name, params string[] args)
    {
        var token = Settings.MisplacedTokenTests.Token;

        var (exit, output, error) = await RunAsync([.. args, "--no-startup-check", "--url", "http://127.0.0.1:0"], env => env[name] = token);

        Assert.Equal(2, exit);
        Assert.Contains("holds what looks like a bot token", error, StringComparison.Ordinal);
        Assert.DoesNotContain(token, output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, "--no-startup-check")]
    [InlineData(2, "--no-startup-check", "--transport", "http", "--url", "http://127.0.0.1:0")]
    [InlineData(1, "--doctor")]
    public async Task A_bot_token_in_appsettings_is_found_and_not_printed(int code, params string[] args)
    {
        var token = Settings.MisplacedTokenTests.Token;
        var folder = Directory.CreateTempSubdirectory("chordly-settings-");
        try
        {
            var json = $$"""{ "Discord": { "Identity": { "Bio": "{{token}}" } } }""";
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "appsettings.json"), json, TestContext.Current.CancellationToken);

            var (exit, output, error) = await RunAsync([.. args, "--contentRoot", folder.FullName]);

            Assert.Equal(code, exit);
            Assert.Contains("Discord:Identity:Bio holds what looks like a bot token", output + error, StringComparison.Ordinal);
            Assert.DoesNotContain(token, output + error, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_listen_address_added_to_the_settings_file_while_running_is_not_opened()
    {
        var folder = Directory.CreateTempSubdirectory("chordly-reload-");
        var settings = Path.Combine(folder.FullName, "appsettings.json");
        await File.WriteAllTextAsync(settings, "{}", TestContext.Current.CancellationToken);
        var (port, added) = (FreePort(), FreePort());
        using var process = Process.Start(Start(["--transport", "http", "--url", $"http://127.0.0.1:{port}", "--no-startup-check", "--contentRoot", folder.FullName]))!;
        using HttpClient http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            _ = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            _ = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            Assert.True(await WaitUntilUpAsync(http, process), "The server did not start listening.");

            // Loopback here too: what matters is that nothing is opened that the guard never saw.
            var json = $$"""{ "AllowedHosts": "localhost", "Kestrel": { "Endpoints": { "added": { "Url": "http://127.0.0.1:{{added}}" } } } }""";
            await File.WriteAllTextAsync(settings, json, TestContext.Current.CancellationToken);

            // AllowedHosts still reloads, so a refusal of this Host shows the server has read the new file. The endpoints of a
            // reloading server would be opened at about the same moment.
            await WaitForAsync(async () => (await http.GetAsync("/healthz", TestContext.Current.CancellationToken)).StatusCode == HttpStatusCode.BadRequest);
            await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
            using TcpClient client = new();
            await Assert.ThrowsAnyAsync<SocketException>(async () => await client.ConnectAsync(IPAddress.Loopback, added, TestContext.Current.CancellationToken));
            using HttpRequestMessage named = new(HttpMethod.Get, "/healthz");
            named.Headers.Host = "localhost";
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(named, TestContext.Current.CancellationToken)).StatusCode);
        }
        finally
        {
            await StopAsync(process);
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_renewed_certificate_file_is_served_without_a_restart()
    {
        var folder = Directory.CreateTempSubdirectory("chordly-certificate-");
        var file = Path.Combine(folder.FullName, "server.pfx");
        var password = Guid.NewGuid().ToString("N");
        var first = WriteCertificate(file, password);
        var port = FreePort();
        using var process = Process.Start(Start([
            "--transport", "http", "--no-startup-check",
            $"--Kestrel:Endpoints:tls:Url=https://127.0.0.1:{port}",
            $"--Kestrel:Endpoints:tls:Certificate:Path={file}",
            $"--Kestrel:Endpoints:tls:Certificate:Password={password}"]))!;
        try
        {
            _ = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            _ = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await WaitForAsync(() => ServesAsync(port, first));

            var renewed = WriteCertificate(file, password);

            await WaitForAsync(() => ServesAsync(port, renewed));
        }
        finally
        {
            await StopAsync(process);
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Writes a new self-signed certificate for this test alone and returns its thumbprint.</summary>
    private static string WriteCertificate(string file, string password)
    {
        using var key = RSA.Create(2048);
        CertificateRequest request = new("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllBytes(file, certificate.Export(X509ContentType.Pfx, password));
        return certificate.Thumbprint;
    }

    /// <summary>Whether a loopback port serves the certificate with this thumbprint. No other certificate is accepted.</summary>
    private static async Task<bool> ServesAsync(int port, string thumbprint)
    {
        // A handshake can stall while the server swaps the certificate, and nothing else would ever end the wait.
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        attempt.CancelAfter(TimeSpan.FromSeconds(10));
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, port, attempt.Token);
        await using SslStream stream = new(
            client.GetStream(),
            leaveInnerStreamOpen: false,
            (_, certificate, _, _) => certificate is X509Certificate2 served && served.Thumbprint == thumbprint);
        await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "localhost" }, attempt.Token);
        return true;
    }

    /// <summary>Tries until something holds, for up to a minute. A connection that is not there yet counts as not holding.</summary>
    private static async Task WaitForAsync(Func<Task<bool>> holds)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (await holds())
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is SocketException or IOException or HttpRequestException or System.Security.Authentication.AuthenticationException)
            {
                // Not yet.
            }
            catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                // One attempt took too long. Try again.
            }

            Assert.True(watch.Elapsed < TimeSpan.FromMinutes(1), "What was waited for did not happen.");
            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task A_content_root_that_is_not_there_is_a_message_not_a_crash()

    {
        var (exit, output, error) = await RunAsync(["--contentRoot", "a-folder-that-is-not-there"]);

        Assert.Equal(2, exit);
        Assert.Contains("ERROR: --contentRoot does not name a folder.", error, StringComparison.Ordinal);
        Assert.DoesNotContain("a-folder-that-is-not-there", output + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_urls_option_is_listened_on_and_guarded_like_url()
    {
        var port = FreePort();

        var (exit, _, error) = await RunAsync(["--transport", "http", "--urls", $"http://0.0.0.0:{port}", "--no-startup-check"]);

        Assert.Equal(2, exit);
        Assert.Contains($"Refusing to listen on http://0.0.0.0:{port} without CHORDLY_HTTP_TOKEN", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--Kestrel:Endpoints:a:Url=http://0.0.0.0:1")]
    [InlineData("--url", "http://127.0.0.1:")]
    [InlineData("--urls", "http://127.0.0.1:80a")]
    public async Task A_network_address_cannot_get_past_the_guard_another_way(params string[] address)
    {
        var (exit, _, error) = await RunAsync(["--transport", "http", "--no-startup-check", .. address]);

        Assert.Equal(2, exit);
        Assert.Contains("without CHORDLY_HTTP_TOKEN", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_key_below_a_safety_setting_does_not_lift_it()
    {
        var (exit, output, _) = await RunAsync(["--client-config", "codex", "--Discord:Tools:Groups:0=server"], env => env["CHORDLY_TOOL_GROUPS"] = "messages");

        Assert.Equal(0, exit);
        Assert.Contains("CHORDLY_TOOL_GROUPS = \"messages\"", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_healthcheck_of_an_address_without_a_scheme_is_a_message_not_a_crash()
    {
        var (exit, _, error) = await RunAsync(["--healthcheck", "--url", "localhost:8085"]);

        Assert.Equal(2, exit);
        Assert.Contains("'localhost:8085' is not a valid listen address.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_http_server_open_to_the_network_without_a_token_refuses_to_start()
    {
        var (exit, _, error) = await RunAsync(["--transport", "http", "--url", $"http://0.0.0.0:{FreePort()}", "--no-startup-check"]);

        Assert.Equal(2, exit);
        Assert.Contains("CHORDLY_HTTP_TOKEN", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_token_that_is_not_a_bot_token_exits_with_a_message()
    {
        var (exit, _, error) = await RunAsync(["--transport", "stdio"], env => env["CHORDLY_DISCORD_TOKEN"] = "not a token");

        Assert.NotEqual(0, exit);
        Assert.Contains("ERROR:", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stdio_server_starts_without_contacting_discord_and_stops_when_its_input_closes()
    {
        using var process = Process.Start(Start(["--transport", "stdio", "--no-startup-check"], stdin: true))!;
        try
        {
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            _ = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);

            process.StandardInput.Close();
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(timeout.Token);

            Assert.Equal(0, process.ExitCode);
            Assert.DoesNotContain("ERROR", await error, StringComparison.Ordinal);
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    [Fact]
    public async Task A_stdio_server_answers_over_its_real_input_and_output_and_logs_nothing_of_the_transport()
    {
        using var process = Process.Start(Start(["--transport", "stdio", "--no-startup-check"], stdin: true))!;
        try
        {
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""");
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            await process.StandardInput.FlushAsync(timeout.Token);

            // The server answers requests side by side, so the two answers can come in either order.
            var answers = new Dictionary<int, System.Text.Json.JsonElement>();
            while (answers.Count < 2)
            {
                using var line = System.Text.Json.JsonDocument.Parse((await process.StandardOutput.ReadLineAsync(timeout.Token))!);
                answers.Add(line.RootElement.GetProperty("id").GetInt32(), line.RootElement.GetProperty("result").Clone());
            }

            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);

            Assert.True(answers[1].TryGetProperty("serverInfo", out _));
            Assert.Equal(ExpectedTools.Count, answers[2].GetProperty("tools").GetArrayLength());
            Assert.Equal(0, process.ExitCode);
            Assert.DoesNotContain("PooledStdioTransport", await error, StringComparison.Ordinal);
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    [Fact]
    public async Task An_http_server_answers_health_and_tools_requests_and_refuses_the_wrong_caller()
    {
        var (process, http) = await StartHttpServerAsync(new string('k', 40));
        try
        {
            var health = await http.GetAsync("/healthz", TestContext.Current.CancellationToken);
            var tools = await http.GetAsync("/tools", TestContext.Current.CancellationToken);
            var noToken = await http.PostAsync("/mcp", new StringContent("{}"), TestContext.Current.CancellationToken);
            using HttpRequestMessage wrongHost = new(HttpMethod.Get, "/tools");
            wrongHost.Headers.Host = "evil.example";
            var refused = await http.SendAsync(wrongHost, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            Assert.Equal(HttpStatusCode.OK, tools.StatusCode);
            Assert.Contains($"{ExpectedTools.Count} tools", await tools.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
        finally
        {
            http.Dispose();
            await StopAsync(process);
            process.Dispose();
        }
    }

    /// <summary>
    /// Starts the HTTP server on a free port. The port is given up before the server binds it, so another program could take it in
    /// between; if the server then fails to start, the whole attempt is repeated on a new port.
    /// </summary>
    private static async Task<(Process Process, HttpClient Http)> StartHttpServerAsync(string token)
    {
        for (var attempt = 1; ; attempt++)
        {
            var port = FreePort();
            var process = Process.Start(Start(["--transport", "http", "--url", $"http://127.0.0.1:{port}", "--no-startup-check"], env => env["CHORDLY_HTTP_TOKEN"] = token))!;
            _ = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            _ = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            HttpClient http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
            try
            {
                if (await WaitUntilUpAsync(http, process) || attempt == 3)
                {
                    Assert.True(!process.HasExited, "The server exited before it started listening.");
                    return (process, http);
                }
            }
            catch
            {
                http.Dispose();
                KillIfRunning(process);
                process.Dispose();
                throw;
            }

            http.Dispose();
            process.Dispose();
        }
    }

    private static int FreePort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<bool> WaitUntilUpAsync(HttpClient http, Process process)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (!process.HasExited)
        {
            try
            {
                if ((await http.GetAsync("/healthz", timeout.Token)).IsSuccessStatusCode)
                {
                    return true;
                }
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }

            await Task.Delay(500, timeout.Token);
        }

        return false;
    }

    /// <summary>
    /// Asks the server to shut down so it can write its coverage data (a killed process loses it). Windows has no way to send the
    /// signal to a child without a console of its own, so there the process is simply ended.
    /// </summary>
    private static async Task StopAsync(Process process)
    {
        if (process.HasExited)
        {
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            using var kill = Process.Start(new ProcessStartInfo("kill", ["-TERM", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]) { UseShellExecute = false });
            await kill!.WaitForExitAsync();
            using CancellationTokenSource grace = new(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(grace.Token);
                return;
            }
            catch (OperationCanceledException)
            {
                // Did not stop in time: fall through and end it.
            }
        }

        process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync();
    }
}
