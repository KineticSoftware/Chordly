using System.Collections.Frozen;

namespace Chordly.Hosting.Settings;

/// <summary>
/// Every <c>CHORDLY_*</c> setting can also be given as a command-line option: drop the prefix, lower-case the name and use dashes,
/// so <c>CHORDLY_DISCORD_TOKEN_FILE</c> becomes <c>--discord-token-file</c>. Only that spelling is accepted: <c>--Discord-Token-File</c> and <c>--discord_token_file</c> are errors. The value follows the option (<c>--readonly true</c>)
/// or is attached (<c>--readonly=true</c>); an option with no value means <c>true</c>. An option wins over the environment variable.
/// An option that is neither a setting nor a command is an error, because a typo such as <c>--read-only</c> would otherwise be
/// ignored without a word.
/// </summary>
internal sealed class CommandLineSettings
{
    private const string Prefix = "CHORDLY_";

    /// <summary>Every environment variable that is a setting (a test checks that this list matches the source).</summary>
    internal static readonly FrozenSet<string> Known = new[]
    {
        "CHORDLY_ALLOWED_GUILD_IDS",
        "CHORDLY_BOT_APPLY_IDENTITY",
        "CHORDLY_BOT_AVATAR_PATH",
        "CHORDLY_BOT_BANNER_PATH",
        "CHORDLY_BOT_BIO",
        "CHORDLY_BOT_NICKNAME",
        "CHORDLY_COMMANDS_ENABLED",
        "CHORDLY_COMMANDS_ENFORCE_IDENTITY",
        "CHORDLY_CONFIRM_DESTRUCTIVE",
        "CHORDLY_DATA_DIR",
        "CHORDLY_DIRECT_MESSAGES",
        "CHORDLY_DISCORD_GUILD_ID",
        "CHORDLY_DISCORD_TOKEN",
        "CHORDLY_DISCORD_TOKEN_FILE",
        "CHORDLY_HTTP_ALLOWED_HOSTS",
        "CHORDLY_HTTP_ALLOWED_ORIGINS",
        "CHORDLY_HTTP_TOKEN",
        "CHORDLY_HTTP_TOKEN_FILE",
        "CHORDLY_HTTP_TOOLS_PAGE",
        "CHORDLY_HTTP_URL",
        "CHORDLY_PERSONA_ENABLED",
        "CHORDLY_PERSONA_FILE",
        "CHORDLY_PRESENCE_ACTIVITY",
        "CHORDLY_PRESENCE_ENABLED",
        "CHORDLY_PRESENCE_HOLD_SECONDS",
        "CHORDLY_PRESENCE_STATUS",
        "CHORDLY_PREVIEW",
        "CHORDLY_READONLY",
        "CHORDLY_TOOL_GROUPS",
        "CHORDLY_TRANSPORT",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The options that run a command or choose how to launch; they are read where they are used (a test checks this list too).</summary>
    internal static readonly FrozenSet<string> Commands = new[]
    {
        "--application-id",
        "--client-config",
        "--commands",
        "--doctor",
        "--groups",
        "--guild",
        "--healthcheck",
        "--include-optional",
        "--no-startup-check",
        "--print-invite",
        "--print-tool-permissions",
        "--transport",
        "--url",
        "--version",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The standard .NET host options that are allowed on the command line as they always were.</summary>
    private static readonly FrozenSet<string> HostOptions = new[]
    {
        "--applicationName",
        "--contentRoot",
        "--environment",
        "--urls",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, string> _values;

    private CommandLineSettings(Dictionary<string, string> values) => _values = values;

    /// <summary>Reads the settings out of the command line.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The settings given as options.</returns>
    /// <exception cref="ArgumentException">An option is neither a setting nor a command.</exception>
    public static CommandLineSettings Parse(string[] args)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Length <= 2 || !arg.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var equals = arg.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? arg[2..] : arg[2..equals];

            // --Section:Key=value is the host's own configuration syntax and keeps working.
            if (name.Contains(':', StringComparison.Ordinal) || Commands.Contains("--" + name) || HostOptions.Contains("--" + name))
            {
                continue;
            }

            // Lower case letters, digits and dashes only, so there is exactly one way to write each option.
            var variable = Prefix + name.ToUpperInvariant().Replace('-', '_');
            if (!IsOptionName(name) || !Known.Contains(variable))
            {
                throw new ArgumentException(
                    $"Unknown option '--{name}'. A setting is its CHORDLY_ variable without the prefix, in lower case with dashes (only that spelling works), "
                    + "for example --discord-token-file for CHORDLY_DISCORD_TOKEN_FILE (see the README).");
            }

            values[variable] = equals >= 0
                ? arg[(equals + 1)..]
                : i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
        }

        return new CommandLineSettings(values);
    }

    /// <summary>Whether a name is written the one accepted way: lower case letters, digits and dashes.</summary>
    /// <param name="name">The text after the two dashes.</param>
    /// <returns>True when every character is a lower case letter, a digit or a dash.</returns>
    private static bool IsOptionName(string name)
    {
        foreach (var c in name)
        {
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The command line as .NET's own configuration reader may see it. That reader takes whatever follows an option as its value,
    /// so one of ours that has no value is given <c>true</c>, and the option after it (such as <c>--Discord:Preview=true</c>) is
    /// not lost.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>A copy with those values filled in.</returns>
    public static string[] ForHost(string[] args)
    {
        var read = (string[])args.Clone();
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i + 1].StartsWith("--", StringComparison.Ordinal) && IsOurs(args[i]))
            {
                read[i] = args[i] + "=true";
            }
        }

        return read;
    }

    /// <summary>Whether an argument is one of our own settings or commands, written without a value attached.</summary>
    /// <param name="arg">The argument.</param>
    /// <returns>True for a command or a setting's option.</returns>
    private static bool IsOurs(string arg)
        => Commands.Contains(arg)
            || (arg.StartsWith("--", StringComparison.Ordinal) && IsOptionName(arg[2..]) && Known.Contains(Prefix + arg[2..].ToUpperInvariant().Replace('-', '_')));

    /// <summary>A lookup that answers from the command-line options first and from <paramref name="getEnvironmentVariable"/> otherwise.</summary>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <returns>The combined lookup, used wherever the program reads a setting by its variable name.</returns>
    public Func<string, string?> Over(Func<string, string?> getEnvironmentVariable)
        => name => _values.TryGetValue(name, out var value) ? value : getEnvironmentVariable(name);
}
