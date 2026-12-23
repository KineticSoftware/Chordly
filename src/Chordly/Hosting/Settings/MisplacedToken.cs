using System.Text.RegularExpressions;

namespace Chordly.Hosting.Settings;

/// <summary>
/// Finds a bot token put into a setting that is not the token. It would be repeated in an error, printed by
/// <c>--client-config</c> or, as a nickname or bio, shown to everyone on Discord. A bot token has a shape of its own, so one
/// check before anything runs covers every setting. An HTTP token has none and cannot be found this way.
/// </summary>
internal static partial class MisplacedToken
{
    /// <summary>What is wrong with the first setting that holds a bot token, or null when none does.</summary>
    /// <param name="settings">Reads a setting by its variable name, from the command line or the environment.</param>
    /// <param name="hostArguments">The command-line arguments for .NET, each as <c>name=value</c>.</param>
    /// <param name="environment">Settings from the environment in .NET's own form, such as <c>Discord__Persona__File</c>.</param>
    /// <returns>The problem, naming the setting and never its value, or null.</returns>
    public static string? Problem(Func<string, string?> settings, IReadOnlyList<string> hostArguments, IConfiguration environment)
    {
        foreach (var variable in CommandLineSettings.Known.Keys)
        {
            if (variable is not ("CHORDLY_DISCORD_TOKEN" or "CHORDLY_HTTP_TOKEN") && settings(variable) is { } value && HoldsBotToken(value))
            {
                return Message(variable);
            }
        }

        foreach (var argument in hostArguments)
        {
            var equals = argument.IndexOf('=', StringComparison.Ordinal);
            var name = argument.AsSpan(0, equals);
            if (!name.Equals("--Discord:Token", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("--Discord:Http:Token", StringComparison.OrdinalIgnoreCase)
                && HoldsBotToken(argument.AsSpan(equals + 1)))
            {
                // The name is not repeated: a mistyped one can itself hold the token.
                return Message("A --Section:Key or host option");
            }
        }

        foreach (var (key, value) in environment.GetSection("Discord").AsEnumerable(makePathsRelative: true))
        {
            if (!key.Equals("Token", StringComparison.OrdinalIgnoreCase) && !key.Equals("Http:Token", StringComparison.OrdinalIgnoreCase)
                && value is not null && HoldsBotToken(value))
            {
                return Message("A Discord__ environment variable");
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
