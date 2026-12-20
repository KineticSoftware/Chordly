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

    /// <summary>The value after a command-line flag.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="index">The position of the flag; moved on to the value.</param>
    /// <returns>The value.</returns>
    private static string ValueOf(string[] args, ref int index)
        => index + 1 < args.Length
            ? args[++index]
            : throw new ArgumentException($"{args[index]} needs a value.");

    /// <summary>
    /// Resolves launch options. Command-line arguments (<c>--transport</c>, <c>--url</c>) win over the
    /// <c>CHORDLY_TRANSPORT</c> / <c>CHORDLY_HTTP_URL</c> environment variables. <c>--no-startup-check</c> skips the
    /// token check against Discord (for offline protocol testing only).
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <returns>The launch options.</returns>
    // Other arguments are left alone: the host reads its own settings (--Key=value) from the same command line.
    public static LaunchOptions Parse(string[] args, Func<string, string?> getEnvironmentVariable)
    {
        var transport = getEnvironmentVariable("CHORDLY_TRANSPORT");
        var url = getEnvironmentVariable("CHORDLY_HTTP_URL");
        var skipStartupCheck = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--transport":
                    transport = ValueOf(args, ref i);
                    break;
                case "--url":
                    url = ValueOf(args, ref i);
                    break;
                case "--no-startup-check":
                    skipStartupCheck = true;
                    break;
                case var a when a.StartsWith("--transport=", StringComparison.Ordinal):
                    transport = a["--transport=".Length..];
                    break;
                case var a when a.StartsWith("--url=", StringComparison.Ordinal):
                    url = a["--url=".Length..];
                    break;
            }
        }

        var kind = (transport?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "stdio" => TransportKind.Stdio,
            "http" => TransportKind.Http,
            var other => throw new ArgumentException(
                $"Unknown transport '{other}'. Use 'stdio' (default) or 'http'."),
        };

        return new LaunchOptions(kind, string.IsNullOrWhiteSpace(url) ? DefaultHttpUrl : url.Trim(), skipStartupCheck);
    }
}
