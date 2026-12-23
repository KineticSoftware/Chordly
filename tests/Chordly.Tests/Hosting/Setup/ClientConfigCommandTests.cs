using System.Text.Json;
using Chordly.Hosting.Settings;
using Chordly.Hosting.Setup;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Hosting.Setup;

/// <summary>The command that prints the settings for an MCP client.</summary>
public class ClientConfigCommandTests
{
    private const string HttpToken = "http-secret-0123456789012345678901234567890";

    private static (int Exit, string Output, string Error) Run(string[] args, bool windows = true, params (string Name, string Value)[] settings)
        => Run(args, [], windows, settings);

    private static (int Exit, string Output, string Error) Run(
        string[] args, (string Key, string Value)[] hostSettings, bool windows = true, params (string Name, string Value)[] settings)
    {
        var host = new ConfigurationBuilder()
            .AddInMemoryCollection(hostSettings.Select(s => KeyValuePair.Create($"Discord:{s.Key}", (string?)s.Value)))
            .Build();
        using StringWriter output = new(), error = new();
        var values = settings.ToDictionary(s => s.Name, s => s.Value, StringComparer.Ordinal);

        var exit = ClientConfigCommand.Run(CommandLineSettings.Parse(args), name => values.GetValueOrDefault(name), host, output, error, windows);

        return (exit, output.ToString().ReplaceLineEndings("\n"), error.ToString());
    }

    [Theory]
    [InlineData("claude-code")]
    [InlineData("claude-desktop")]
    [InlineData("cursor")]
    [InlineData("codex")]
    public void No_client_is_ever_given_a_token(string client)
    {
        var (exit, output, error) = Run(
            ["--client-config", client], settings: [("CHORDLY_DISCORD_TOKEN", FakeDiscordHandler.Token), ("CHORDLY_HTTP_TOKEN", HttpToken)]);

        Assert.Equal(0, exit);
        Assert.Contains("YOUR_BOT_TOKEN", output, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.Token, output + error, StringComparison.Ordinal);
        Assert.DoesNotContain(HttpToken, output + error, StringComparison.Ordinal);
        Assert.DoesNotContain("CHORDLY_HTTP_TOKEN", output, StringComparison.Ordinal);
        Assert.Contains("never printed", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Token")]
    [InlineData("Token:Backup")]
    [InlineData("Http:Token:Old")]
    [InlineData("BotToken")]
    public void No_setting_named_for_a_token_is_carried(string key)
    {
        var (exit, output, error) = Run(["--client-config", "codex"], [(key, "not-to-be-printed")]);

        Assert.Equal(0, exit);
        Assert.DoesNotContain("not-to-be-printed", output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("claude-desktop", "claude_desktop_config.json")]
    [InlineData("cursor", "mcp.json")]
    public void The_json_clients_get_a_server_entry_with_the_settings_in_force(string client, string file)
    {
        var (exit, output, error) = Run(
            ["--client-config", client],
            settings: [("CHORDLY_TOOL_GROUPS", "Messages,Server"), ("CHORDLY_DISCORD_GUILD_ID", "123456789012345678"), ("CHORDLY_PRESENCE_ACTIVITY", "Watching the \"chat\" 🎉")]);

        Assert.Equal(0, exit);
        using var json = JsonDocument.Parse(output);
        var server = json.RootElement.GetProperty("mcpServers").GetProperty("chordly");
        Assert.Equal("dnx", server.GetProperty("command").GetString());
        Assert.Equal(["Chordly", "--yes"], server.GetProperty("args").EnumerateArray().Select(a => a.GetString()));
        var environment = server.GetProperty("env");
        Assert.Equal("YOUR_BOT_TOKEN", environment.GetProperty("CHORDLY_DISCORD_TOKEN").GetString());
        Assert.Equal("Messages,Server", environment.GetProperty("CHORDLY_TOOL_GROUPS").GetString());
        Assert.Equal("123456789012345678", environment.GetProperty("CHORDLY_DISCORD_GUILD_ID").GetString());
        Assert.Equal("Watching the \"chat\" 🎉", environment.GetProperty("CHORDLY_PRESENCE_ACTIVITY").GetString());
        Assert.Contains(file, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Codex_gets_toml_with_quotes_backslashes_and_control_characters_escaped()
    {
        var (exit, output, error) = Run(["--client-config", "codex"], settings: [("CHORDLY_PRESENCE_ACTIVITY", "a \"b\" c\\d\te 🎉")]);

        Assert.Equal(0, exit);
        Assert.StartsWith("[mcp_servers.chordly]\ncommand = \"dnx\"\nargs = [\"Chordly\", \"--yes\"]\n\n[mcp_servers.chordly.env]\n", output, StringComparison.Ordinal);
        Assert.Contains("CHORDLY_PRESENCE_ACTIVITY = \"a \\\"b\\\" c\\\\d\\u0009e 🎉\"", output, StringComparison.Ordinal);
        Assert.Contains("config.toml", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("plain_value", true, "CHORDLY_PRESENCE_ACTIVITY=plain_value")]
    [InlineData("two words", true, "'CHORDLY_PRESENCE_ACTIVITY=two words'")]
    [InlineData("a,b", true, "'CHORDLY_PRESENCE_ACTIVITY=a,b'")]
    [InlineData("a,b", false, "CHORDLY_PRESENCE_ACTIVITY=a,b")]
    [InlineData(@"a\b", true, @"CHORDLY_PRESENCE_ACTIVITY=a\b")]
    [InlineData(@"a\b", false, @"'CHORDLY_PRESENCE_ACTIVITY=a\b'")]
    [InlineData("it's $HOME", true, "'CHORDLY_PRESENCE_ACTIVITY=it''s $HOME'")]
    [InlineData("it's $HOME", false, @"'CHORDLY_PRESENCE_ACTIVITY=it'\''s $HOME'")]
    [InlineData("team\u2019s chat", true, "'CHORDLY_PRESENCE_ACTIVITY=team\u2019\u2019s chat'")]
    [InlineData("team\u2019s chat", false, "'CHORDLY_PRESENCE_ACTIVITY=team\u2019s chat'")]
    public void The_claude_code_command_quotes_what_the_shell_would_change(string value, bool windows, string word)
    {
        var (exit, output, _) = Run(["--client-config", "claude-code"], windows, ("CHORDLY_PRESENCE_ACTIVITY", value));

        Assert.Equal(0, exit);
        Assert.Equal($"claude mcp add discord --env CHORDLY_DISCORD_TOKEN=YOUR_BOT_TOKEN --env {word} -- dnx Chordly --yes\n", output);
    }

    [Fact]
    public void A_token_file_and_other_paths_are_named_in_full_and_not_read()
    {
        var (exit, output, error) = Run(
            ["--client-config", "cursor"],
            settings: [("CHORDLY_DISCORD_TOKEN_FILE", "token.txt"), ("CHORDLY_PERSONA_FILE", "voice.md"), ("CHORDLY_BOT_AVATAR_PATH", "face.png"), ("CHORDLY_DATA_DIR", "state")]);

        Assert.Equal(0, exit);
        using var json = JsonDocument.Parse(output);
        var environment = json.RootElement.GetProperty("mcpServers").GetProperty("chordly").GetProperty("env");
        Assert.Equal(Path.GetFullPath("token.txt"), environment.GetProperty("CHORDLY_DISCORD_TOKEN_FILE").GetString());
        Assert.Equal(Path.GetFullPath("voice.md"), environment.GetProperty("CHORDLY_PERSONA_FILE").GetString());
        Assert.Equal(Path.GetFullPath("face.png"), environment.GetProperty("CHORDLY_BOT_AVATAR_PATH").GetString());
        Assert.Equal(Path.GetFullPath("state"), environment.GetProperty("CHORDLY_DATA_DIR").GetString());
        Assert.False(environment.TryGetProperty("CHORDLY_DISCORD_TOKEN", out _));
        Assert.DoesNotContain("YOUR_BOT_TOKEN", output + error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_token_file_below_a_folder_is_printed_before_it_exists()
    {
        var (exit, output, _) = Run(["--client-config", "cursor"], settings: [("CHORDLY_DISCORD_TOKEN_FILE", "secrets/discord-token.txt")]);

        Assert.Equal(0, exit);
        using var json = JsonDocument.Parse(output);
        var environment = json.RootElement.GetProperty("mcpServers").GetProperty("chordly").GetProperty("env");
        Assert.Equal(Path.GetFullPath("secrets/discord-token.txt"), environment.GetProperty("CHORDLY_DISCORD_TOKEN_FILE").GetString());
    }

    [Fact]
    public void A_token_given_where_its_file_belongs_is_not_printed()
    {
        var (exit, output, error) = Run(["--client-config", "cursor"], settings: [("CHORDLY_DISCORD_TOKEN_FILE", FakeDiscordHandler.Token)]);

        Assert.Equal(2, exit);
        Assert.Contains("the path is not shown", error, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.Token, output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Persona:File")]
    [InlineData("Identity:AvatarPath")]
    [InlineData("Identity:BannerPath")]
    public void A_token_given_as_a_path_in_the_hosts_own_form_is_not_printed(string key)
    {
        const string token = "an-http-token-of-thirty-characters";

        var (exit, output, error) = Run(["--client-config", "codex"], [(key, token)]);

        Assert.Equal(2, exit);
        Assert.DoesNotContain(token, output + error, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_in_the_hosts_own_form_come_along_without_tokens()
    {
        var (exit, output, error) = Run(
            ["--client-config", "cursor"],
            [("Tools:ReadOnly", "true"), ("Token", FakeDiscordHandler.Token), ("Http:Token", HttpToken), ("Http:ToolsPage", "false"), ("Persona:File", "voice.md")]);

        Assert.Equal(0, exit);
        using var json = JsonDocument.Parse(output);
        var environment = json.RootElement.GetProperty("mcpServers").GetProperty("chordly").GetProperty("env");
        Assert.Equal(
            ["CHORDLY_DISCORD_TOKEN", "Discord__Persona__File", "Discord__Tools__ReadOnly"],
            environment.EnumerateObject().Select(p => p.Name));
        Assert.Equal(Path.GetFullPath("voice.md"), environment.GetProperty("Discord__Persona__File").GetString());
        Assert.DoesNotContain(FakeDiscordHandler.Token, output + error, StringComparison.Ordinal);
        Assert.DoesNotContain(HttpToken, output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CHORDLY_READONLY", "yes")]
    [InlineData("CHORDLY_PRESENCE_HOLD_SECONDS", "soon")]
    public void A_value_of_the_wrong_kind_prints_nothing_to_paste(string name, string value)
    {
        var (exit, output, error) = Run(["--client-config", "codex"], settings: [(name, value)]);
        var (hostExit, hostOutput, _) = Run(["--client-config", "codex"], [("Tools:ReadOnly", "yes")]);

        Assert.Equal(2, exit);
        Assert.Equal(2, hostExit);
        Assert.Empty(output + hostOutput);
        Assert.Contains($"ERROR: {name} (Discord:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_folder_is_written_without_a_separator_at_its_end()
    {
        var folder = "state" + Path.DirectorySeparatorChar;

        var (_, output, _) = Run(["--client-config", "codex"], settings: [("CHORDLY_DATA_DIR", folder)]);

        var written = Path.GetFullPath("state").Replace("\\", "\\\\", StringComparison.Ordinal);
        Assert.Contains($"CHORDLY_DATA_DIR = \"{written}\"", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a \"quote\"", true, true)]
    [InlineData("ends in \\", true, true)]
    [InlineData("ends-in\\", true, false)]
    [InlineData("plain words", true, false)]
    [InlineData("a \"quote\"", false, false)]
    public void A_value_windows_powershell_would_change_is_pointed_out(string value, bool windows, bool warned)
    {
        var (exit, _, error) = Run(["--client-config", "claude-code"], windows, ("CHORDLY_PRESENCE_ACTIVITY", value));

        Assert.Equal(0, exit);
        Assert.Equal(warned, error.Contains("PowerShell 7.3", StringComparison.Ordinal));
        Assert.Equal(windows, error.Contains("Run this command in PowerShell.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_token_given_in_the_hosts_own_form_guards_the_http_command()
    {
        var (exit, output, _) = Run(["--client-config", "claude-code", "--transport", "http"], [("Http:Token", HttpToken)]);

        Assert.Equal(0, exit);
        Assert.Contains("--header 'Authorization: Bearer YOUR_HTTP_TOKEN'", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("CHORDLY_HTTP_TOKEN", true)]
    [InlineData("CHORDLY_HTTP_TOKEN_FILE", true)]
    public void Over_http_claude_code_is_told_the_address_and_never_the_token(string? variable, bool guarded)
    {
        List<(string, string)> settings = [("CHORDLY_TRANSPORT", "http"), ("CHORDLY_HTTP_URL", "http://0.0.0.0:9000")];
        if (variable is not null)
        {
            settings.Add((variable, HttpToken));
        }

        var (exit, output, error) = Run(["--client-config", "claude-code"], settings: [.. settings]);

        var header = guarded ? " --header 'Authorization: Bearer YOUR_HTTP_TOKEN'" : string.Empty;
        Assert.Equal(0, exit);
        Assert.Equal($"claude mcp add discord --transport http http://127.0.0.1:9000/mcp{header}\n", output);
        Assert.Equal(guarded, error.Contains("never printed", StringComparison.Ordinal));
        Assert.DoesNotContain(HttpToken, output + error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new[] { "--client-config" }, "needs a client")]
    [InlineData(new[] { "--client-config", "notepad" }, "needs a client")]
    [InlineData(new[] { "--client-config=" }, "needs a client")]
    [InlineData(new[] { "--client-config", "codex", "--transport", "carrier-pigeon" }, "Unknown transport")]
    [InlineData(new[] { "--client-config", "cursor", "--transport", "http" }, "only claude-code")]
    [InlineData(new[] { "--client-config", "claude-code", "--transport", "http", "--url", "not a url" }, "not a valid listen address")]
    public void Bad_arguments_print_an_error_and_nothing_to_paste(string[] args, string message)
    {
        var (exit, output, error) = Run(args);

        Assert.Equal(2, exit);
        Assert.Empty(output);
        Assert.Contains("ERROR:", error, StringComparison.Ordinal);
        Assert.Contains(message, error, StringComparison.Ordinal);
    }
}
