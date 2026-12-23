using Chordly.Configuration;
using Chordly.Hosting.Settings;

namespace Chordly.Hosting.Http;

/// <summary>
/// <c>--healthcheck</c>: asks the running server's <c>/healthz</c> endpoint and exits 0 when it answers. The container image has no
/// shell and no curl, so the server binary is its own probe (for Docker's health check). It reads the same <c>--url</c> and
/// <c>CHORDLY_HTTP_URL</c> settings as the server, so a probe started with the container's environment finds the right port.
/// </summary>
internal static class HealthCheck
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(5);

    /// <summary>The <c>/healthz</c> address to ask: the first listen address, with a wildcard host replaced by the loopback address.</summary>
    /// <param name="urls">The <c>;</c>-separated listen addresses.</param>
    /// <returns>The health address.</returns>
    internal static Uri Target(string urls)
    {
        var first = urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var one, ..] ? one : LaunchOptions.DefaultHttpUrl;
        foreach (var wildcard in new[] { "://+", "://*", "://0.0.0.0", "://[::]" })
        {
            first = first.Replace(wildcard, "://127.0.0.1", StringComparison.Ordinal);
        }

        return Uri.TryCreate(first.TrimEnd('/') + "/healthz", UriKind.Absolute, out var target)
            ? target
            : throw new ArgumentException($"{Shown(urls)} is not a valid listen address.");
    }

    /// <summary>The listen address for an error message. One with a scheme and no user name is an address, not a token.</summary>
    /// <param name="urls">The listen addresses as given.</param>
    /// <returns>The text in quotes, or a note that it is not shown.</returns>
    private static string Shown(string urls)
        => urls.Contains("://", StringComparison.Ordinal) && !urls.Contains('@', StringComparison.Ordinal) ? $"'{urls}'" : SettingText.Quoted(urls);

    /// <summary>Returns 0 when the server answers healthy, 1 when it does not, and 2 for bad arguments.</summary>
    /// <param name="commandLine">The command line.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable, so tests can supply their own.</param>
    /// <param name="error">Where problems are written.</param>
    /// <param name="handler">The HTTP handler to use (tests give their own), or null.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(CommandLineSettings commandLine, Func<string, string?> getEnvironmentVariable, TextWriter error, HttpMessageHandler? handler = null)
    {
        Uri target;
        try
        {
            target = Target(LaunchOptions.Parse(commandLine, getEnvironmentVariable).HttpUrl);
        }
        catch (ArgumentException ex)
        {
            await error.WriteLineAsync($"ERROR: {ex.Message}");
            return 2;
        }

        using var client = handler is null ? new HttpClient { Timeout = s_timeout } : new HttpClient(handler, disposeHandler: false) { Timeout = s_timeout };
        try
        {
            using var response = await client.GetAsync(target);
            if (response.IsSuccessStatusCode)
            {
                return 0;
            }

            await error.WriteLineAsync($"UNHEALTHY: {target} answered {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await error.WriteLineAsync($"UNHEALTHY: {target} did not answer ({ex.Message}).");
        }

        return 1;
    }
}
