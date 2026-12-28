using System.Diagnostics;

namespace Chordly.Tests.Hosting;

public class StartupFailureTests
{
    /// <summary>Runs the real server binary and returns its exit code and error output.</summary>
    private static async Task<(int ExitCode, string Error)> RunAsync(string transport, Action<IDictionary<string, string?>>? environment = null)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "Chordly.dll");
        ProcessStartInfo start = new("dotnet") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add(dll);
        start.ArgumentList.Add("--transport");
        start.ArgumentList.Add(transport);
        if (transport == "http")
        {
            start.ArgumentList.Add("--url");
            start.ArgumentList.Add("http://127.0.0.1:0");
        }

        start.Environment.Remove("CHORDLY_DISCORD_TOKEN");
        start.Environment.Remove("CHORDLY_HTTP_TOKEN");
        environment?.Invoke(start.Environment);

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await error);
    }

    [Theory]
    [InlineData("stdio")]
    [InlineData("http")]
    public async Task A_missing_token_exits_with_a_message_not_a_crash(string transport)
    {
        var (exitCode, error) = await RunAsync(transport);

        Assert.Equal(1, exitCode);
        Assert.Contains("ERROR:", error, StringComparison.Ordinal);
        Assert.Contains("CHORDLY_DISCORD_TOKEN", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", error, StringComparison.Ordinal);
    }

    // One setting for each place that reads the configuration first: the presence and command settings while the host is being
    // built, the rest when the options are bound.
    [Theory]
    [InlineData("stdio", "CHORDLY_READONLY", "yes")]
    [InlineData("stdio", "CHORDLY_PRESENCE_HOLD_SECONDS", "soon")]
    [InlineData("stdio", "CHORDLY_COMMANDS_ENABLED", "1")]
    [InlineData("stdio", "CHORDLY_PERSONA_ENABLED", "off")]
    [InlineData("http", "CHORDLY_READONLY", "yes")]
    [InlineData("http", "CHORDLY_PRESENCE_HOLD_SECONDS", "soon")]
    [InlineData("http", "CHORDLY_COMMANDS_ENABLED", "1")]
    [InlineData("http", "CHORDLY_PERSONA_ENABLED", "off")]
    public async Task A_setting_of_the_wrong_kind_exits_with_one_line_naming_it(string transport, string variable, string value)
    {
        var (exitCode, error) = await RunAsync(transport, env =>
        {
            env["CHORDLY_DISCORD_TOKEN"] = "not-a-real-token";
            env[variable] = value;
        });

        Assert.Equal(1, exitCode);
        var line = Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith($"ERROR: {variable} ", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("stdio")]
    [InlineData("http")]
    public async Task A_missing_persona_file_exits_with_a_message(string transport)
    {
        var (exitCode, error) = await RunAsync(transport, env =>
        {
            env["CHORDLY_DISCORD_TOKEN"] = "not-a-real-token";
            env["CHORDLY_PERSONA_FILE"] = Path.Combine(Path.GetTempPath(), "no-such-persona-" + Guid.NewGuid().ToString("N"));
        });

        Assert.Equal(1, exitCode);
        Assert.Contains("persona file", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", error, StringComparison.Ordinal);
    }
}
