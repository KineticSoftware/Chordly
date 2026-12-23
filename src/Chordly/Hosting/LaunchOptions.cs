using Chordly.Configuration;
using Chordly.Hosting.Settings;

namespace Chordly.Hosting;

internal enum TransportKind
{
    Stdio,
    Http,
}

/// <summary>How the process was asked to run: transport and (for HTTP) the listen URL.</summary>
internal sealed record LaunchOptions(TransportKind Transport, string HttpUrl, bool SkipStartupCheck = false)
{
    public const string DefaultHttpUrl = "http://127.0.0.1:8085";

    /// <summary>
    /// Resolves launch options. Command-line arguments (<c>--transport</c>, <c>--url</c>) win over the
    /// <c>CHORDLY_TRANSPORT</c> / <c>CHORDLY_HTTP_URL</c> environment variables. <c>--no-startup-check</c> skips the
    /// token check against Discord (for offline protocol testing only).
    /// </summary>
    /// <param name="commandLine">The command line.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <returns>The launch options.</returns>
    /// <exception cref="ArgumentException">An option has no value, or the transport is unknown.</exception>
    public static LaunchOptions Parse(CommandLineSettings commandLine, Func<string, string?> getEnvironmentVariable)
    {
        var transport = commandLine.Text(CommandLineSettings.TransportOption) ?? getEnvironmentVariable("CHORDLY_TRANSPORT");
        var url = commandLine.Text(CommandLineSettings.UrlOption) ?? getEnvironmentVariable("CHORDLY_HTTP_URL") ?? commandLine.HostValue("urls");

        var kind = (transport?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "stdio" => TransportKind.Stdio,
            "http" => TransportKind.Http,
            var other => throw new ArgumentException(
                $"Unknown transport {SettingText.Quoted(other)}. Use 'stdio' (default) or 'http'."),
        };

        return new LaunchOptions(kind, string.IsNullOrWhiteSpace(url) ? DefaultHttpUrl : url.Trim(), commandLine.Has(CommandLineSettings.NoStartupCheckOption));
    }
}
