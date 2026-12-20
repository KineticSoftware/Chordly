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

    [Fact]
    public async Task A_missing_persona_file_exits_with_a_message_over_http()
    {
        var (exitCode, error) = await RunAsync("http", env =>
        {
            env["CHORDLY_DISCORD_TOKEN"] = "not-a-real-token";
            env["CHORDLY_PERSONA_FILE"] = Path.Combine(Path.GetTempPath(), "no-such-persona-" + Guid.NewGuid().ToString("N"));
        });

        Assert.Equal(1, exitCode);
        Assert.Contains("persona file", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", error, StringComparison.Ordinal);
    }
}
