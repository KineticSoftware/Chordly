using System.Text.RegularExpressions;

namespace Chordly.Hosting.Settings;

/// <summary>
/// Finds a bot token put into a setting that is not a token. It would be repeated in an error or a log, printed by
/// <c>--client-config</c> or, as a nickname or bio, shown to everyone on Discord. A bot token has a shape of its own, so it can
/// be looked for in every setting. An HTTP token has none and cannot be found this way.
/// </summary>
internal static partial class MisplacedToken
{
    /// <summary>
    /// What is wrong with anything that can be read before the host is built, which matters because the host repeats some of its
    /// own settings when it cannot use them. Every <c>DOTNET_</c> and <c>ASPNETCORE_</c> variable and host argument is looked at.
    /// </summary>
    /// <param name="commandLine">The command line.</param>
    /// <param name="settings">Reads a setting by its variable name, from the command line or the environment.</param>
    /// <returns>The problem, naming the setting and never its value, or null.</returns>
    public static string? BeforeHost(CommandLineSettings commandLine, Func<string, string?> settings)
        => Problem(commandLine, settings)
            ?? Problem(new ConfigurationBuilder().AddEnvironmentVariables().Build())
            ?? HostProblem(new ConfigurationBuilder().AddEnvironmentVariables("DOTNET_").Build())
            ?? HostProblem(new ConfigurationBuilder().AddEnvironmentVariables("ASPNETCORE_").Build())
            ?? HostProblem(new ConfigurationBuilder().AddCommandLine(commandLine.HostArguments).Build());

    /// <summary>What is wrong with the first setting of a source that only the host reads, whatever its name.</summary>
    /// <param name="host">The settings of that source.</param>
    /// <returns>The problem, naming the setting and never its value, or null.</returns>
    internal static string? HostProblem(IConfiguration host)
    {
        foreach (var (key, value) in host.AsEnumerable())
        {
            if (HoldsBotToken(key))
            {
                return Message("The name of a host setting");
            }

            if (value is not null && HoldsBotToken(value) && !key.EndsWith("Token", StringComparison.OrdinalIgnoreCase))
            {
                return Message($"The host setting {key}");
            }
        }

        return null;
    }

    /// <summary>What is wrong with the first of our options or variables that holds a bot token, or null when none does.</summary>
    /// <param name="commandLine">The command line.</param>
    /// <param name="settings">Reads a setting by its variable name, from the command line or the environment.</param>
    /// <returns>The problem, naming the setting and never its value, or null.</returns>
    public static string? Problem(CommandLineSettings commandLine, Func<string, string?> settings)
    {
        foreach (var variable in CommandLineSettings.Known.Keys)
        {
            if (variable is not ("CHORDLY_DISCORD_TOKEN" or "CHORDLY_HTTP_TOKEN") && settings(variable) is { } value && HoldsBotToken(value))
            {
                return Message(variable);
            }
        }

        foreach (var option in CommandLineSettings.Commands)
        {
            foreach (var value in commandLine.Values(option))
            {
                if (HoldsBotToken(value))
                {
                    return Message(option);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// What is wrong with the first setting in the configuration that holds a bot token, wherever it came from: a file, a
    /// <c>Discord__</c> variable or .NET's own command-line form. Keys that end in <c>Token</c> are left alone.
    /// </summary>
    /// <param name="configuration">The configuration as the server would read it.</param>
    /// <returns>The problem, naming the setting and never its value, or null.</returns>
    public static string? Problem(IConfiguration configuration)
    {
        foreach (var section in (ReadOnlySpan<string>)["Discord", "Logging", "Kestrel", "hostBuilder"])
        {
            foreach (var (key, value) in configuration.GetSection(section).AsEnumerable(makePathsRelative: true))
            {
                // A key can hold the token too (a mistyped argument), and then it is not repeated.
                if (HoldsBotToken(key))
                {
                    return Message($"A key under {section}");
                }

                if (value is not null && HoldsBotToken(value) && !key.EndsWith("Token", StringComparison.OrdinalIgnoreCase))
                {
                    return Message($"{section}:{key}");
                }
            }
        }

        // What the host logs or repeats in its own errors.
        foreach (var key in (ReadOnlySpan<string>)
            ["environment", "applicationName", "contentRoot", "urls", "http_ports", "https_ports", "hostingStartupAssemblies", "hostingStartupExcludeAssemblies"])
        {
            if (configuration[key] is { } value && HoldsBotToken(value))
            {
                return Message(key);
            }
        }

        return null;
    }

    /// <summary>Whether a text is, or contains, something shaped like a bot token.</summary>
    /// <param name="value">The text.</param>
    /// <returns>True when it has the three parts of a bot token.</returns>
    internal static bool HoldsBotToken(ReadOnlySpan<char> value) => BotTokenShape().IsMatch(value);

    /// <summary>The message for a setting that holds a token.</summary>
    /// <param name="setting">What holds it.</param>
    /// <returns>The message.</returns>
    private static string Message(string setting)
        => $"{setting} holds what looks like a bot token, so nothing was done (it is not shown). "
            + "A bot token goes in CHORDLY_DISCORD_TOKEN or CHORDLY_DISCORD_TOKEN_FILE.";

    /// <summary>The bot's ID, a time and a signature, each in base64 and joined by dots.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex(@"[A-Za-z0-9_-]{23,30}\.[A-Za-z0-9_-]{6,7}\.[A-Za-z0-9_-]{27}")]
    private static partial Regex BotTokenShape();
}
