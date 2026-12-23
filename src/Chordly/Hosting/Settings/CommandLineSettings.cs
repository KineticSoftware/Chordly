using System.Collections.Frozen;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using Chordly.Configuration;
using Chordly.Invites;

namespace Chordly.Hosting.Settings;

/// <summary>
/// The command line, read with System.CommandLine. Every <c>CHORDLY_*</c> setting can also be given as an option: drop the prefix,
/// lower-case the name and use dashes, so <c>CHORDLY_DISCORD_TOKEN_FILE</c> becomes <c>--discord-token-file</c>. Only that spelling
/// is accepted: <c>--Discord-Token-File</c> and <c>--discord_token_file</c> are errors. The value follows the option
/// (<c>--readonly true</c>) or is attached (<c>--readonly=true</c>); an option with no value means <c>true</c>. An option wins over
/// the environment variable. An argument that is neither a setting, a command nor meant for .NET is an error, because a typo such
/// as <c>--read-only</c> would otherwise be ignored without a word.
/// </summary>
/// <remarks>
/// Each option is paired with its value here, and the library is given the two as one <c>name=value</c>. Left to itself it takes
/// whatever follows an option as the value (another option too), reads a value such as <c>-h</c> as a request for help, and fails
/// on a switch given twice. So switches are read here, and the host's own arguments are kept from it.
/// </remarks>
internal sealed class CommandLineSettings
{
    public const string DoctorOption = "--doctor";
    public const string ClientConfigOption = "--client-config";
    public const string PrintInviteOption = "--print-invite";
    public const string HealthCheckOption = "--healthcheck";
    public const string PrintToolPermissionsOption = "--print-tool-permissions";
    public const string ShowVersionOption = "--version";
    public const string TransportOption = "--transport";
    public const string UrlOption = "--url";
    public const string NoStartupCheckOption = "--no-startup-check";
    public const string ApplicationIdOption = "--application-id";
    public const string GuildOption = "--guild";
    public const string GroupsOption = "--groups";
    public const string IncludeOptionalOption = "--include-optional";
    public const string CommandsOption = "--commands";

    private const string Prefix = "CHORDLY_";

    private const string Stray = "An argument belongs to no option (it is not shown, in case it is a secret). A value goes right after its "
        + "option, or is attached with '='. --help lists the options.";

    /// <summary>Every environment variable that is a setting, with what <c>--help</c> says about it (a test checks that this list matches the source).</summary>
    internal static readonly FrozenDictionary<string, string> Known = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["CHORDLY_ALLOWED_GUILD_IDS"] = "Server IDs the bot may act in, comma-separated.",
        ["CHORDLY_BOT_APPLY_IDENTITY"] = "Apply the bot profile when the server starts.",
        ["CHORDLY_BOT_AVATAR_PATH"] = "Picture file for the bot's avatar.",
        ["CHORDLY_BOT_BANNER_PATH"] = "Picture file for the bot's banner.",
        ["CHORDLY_BOT_BIO"] = "Text for the bot's bio.",
        ["CHORDLY_BOT_NICKNAME"] = "The bot's nickname.",
        ["CHORDLY_COMMANDS_ENABLED"] = "Offer the /botname command in Discord.",
        ["CHORDLY_COMMANDS_ENFORCE_IDENTITY"] = "Restore remembered nicknames at start-up.",
        ["CHORDLY_CONFIRM_DESTRUCTIVE"] = "Ask before a destructive tool runs.",
        ["CHORDLY_DATA_DIR"] = "Folder for what the server remembers.",
        ["CHORDLY_DIRECT_MESSAGES"] = "true, false, or the user IDs the bot may message.",
        ["CHORDLY_DISCORD_GUILD_ID"] = "Default server ID.",
        ["CHORDLY_DISCORD_TOKEN"] = "The bot token. Prefer the file option: command lines show in process lists.",
        ["CHORDLY_DISCORD_TOKEN_FILE"] = "File holding the bot token.",
        ["CHORDLY_HTTP_ALLOWED_HOSTS"] = "Host names the HTTP server answers to, comma-separated.",
        ["CHORDLY_HTTP_ALLOWED_ORIGINS"] = "Browser origins allowed to call the HTTP server, comma-separated.",
        ["CHORDLY_HTTP_TOKEN"] = "Bearer token HTTP clients send. Prefer the file option.",
        ["CHORDLY_HTTP_TOKEN_FILE"] = "File holding the HTTP bearer token.",
        ["CHORDLY_HTTP_TOOLS_PAGE"] = "Serve the /tools page.",
        ["CHORDLY_HTTP_URL"] = "Where the HTTP server listens.",
        ["CHORDLY_PERSONA_ENABLED"] = "Tell the assistant to write as the persona.",
        ["CHORDLY_PERSONA_FILE"] = "File describing the persona.",
        ["CHORDLY_PRESENCE_ACTIVITY"] = "A fixed custom status for the bot.",
        ["CHORDLY_PRESENCE_ENABLED"] = "Show the bot as online.",
        ["CHORDLY_PRESENCE_HOLD_SECONDS"] = "Seconds a shown mood is kept.",
        ["CHORDLY_PRESENCE_STATUS"] = "online, idle or dnd.",
        ["CHORDLY_PREVIEW"] = "Change nothing: report what a tool would have done.",
        ["CHORDLY_READONLY"] = "Offer only the tools that change nothing.",
        ["CHORDLY_TOOL_GROUPS"] = "Offer only these tool groups, comma-separated.",
        ["CHORDLY_TRANSPORT"] = "stdio or http.",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The options that run a command or choose how to launch. A null value name marks a switch.</summary>
    private static readonly (string Name, string? Value, string Help)[] s_commandTable =
    [
        (DoctorOption, null, "Check the setup, change nothing, then exit."),
        (ClientConfigOption, "client", "Print settings for claude-code, claude-desktop, cursor or codex, then exit."),
        (PrintInviteOption, null, "Print a least-privilege invite link, then exit."),
        (ApplicationIdOption, "id", $"With {PrintInviteOption}: the application ID, if there is no token."),
        (GuildOption, "id", $"With {PrintInviteOption}: the server to invite the bot to."),
        (GroupsOption, "names", $"With {PrintInviteOption}: the tool groups, comma-separated."),
        (IncludeOptionalOption, null, $"With {PrintInviteOption}: add the permissions only some tools use."),
        (CommandsOption, null, $"With {PrintInviteOption}: add the applications.commands scope."),
        (TransportOption, "stdio|http", "How clients connect. The default is stdio."),
        (UrlOption, "url", "Where the HTTP server listens."),
        (NoStartupCheckOption, null, "Start without checking the token with Discord."),
        (HealthCheckOption, null, "Ask a running HTTP server whether it is healthy, then exit."),
        (PrintToolPermissionsOption, null, "Print each tool's permissions as JSON, then exit."),
        (ShowVersionOption, null, "Print the version, then exit."),
    ];

    /// <summary>The names of the command options (a test checks this against the source).</summary>
    internal static readonly FrozenSet<string> Commands = s_commandTable.Select(static c => c.Name).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The option for each setting, and the variable it stands for. The transport is in the command table.</summary>
    private static readonly FrozenDictionary<string, string> s_settings = Known.Keys
        .Where(static variable => variable != "CHORDLY_TRANSPORT")
        .ToFrozenDictionary(static variable => "--" + variable[Prefix.Length..].ToLowerInvariant().Replace('_', '-'), StringComparer.Ordinal);

    /// <summary>The standard .NET host options that are allowed on the command line as they always were.</summary>
    private static readonly FrozenSet<string> s_hostOptions = new[]
    {
        "--applicationName",
        "--contentRoot",
        "--environment",
        "--urls",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // No bundling of single letters and no @file arguments: a value that starts with @ is just a value.
    private static readonly ParserConfiguration s_configuration = new() { EnablePosixBundling = false, ResponseFileTokenReplacer = null };

    private static readonly (RootCommand Root, FrozenDictionary<string, Option> Options) s_parser = Build();

    private readonly ParseResult _result;
    private readonly HashSet<string> _switchedOn;
    private readonly HashSet<string> _withoutValue;
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <summary>Takes what the settings and the problem are from a parsed command line.</summary>
    /// <param name="result">The options and their values as the library read them.</param>
    /// <param name="switchedOn">The switches that are on.</param>
    /// <param name="withoutValue">The command options that need a value and have none.</param>
    /// <param name="hostArguments">The arguments for .NET's own configuration reader.</param>
    /// <param name="misused">What was wrong with how an argument was written, or null.</param>
    private CommandLineSettings(ParseResult result, HashSet<string> switchedOn, HashSet<string> withoutValue, string[] hostArguments, string? misused)
    {
        _result = result;
        _switchedOn = switchedOn;
        _withoutValue = withoutValue;
        HostArguments = hostArguments;

        foreach (var (name, variable) in s_settings)
        {
            // The last of a repeated option wins.
            if (result.GetResult(s_parser.Options[name]) is OptionResult { Tokens: [.., var last] })
            {
                _values[variable] = last.Value;
            }
        }

        Problem = misused ?? Unknown(result) ?? InviteValueMissing(withoutValue);
    }

    /// <summary>
    /// What .NET's configuration reader is given: only its own arguments, each as <c>name=value</c>, so that it cannot pair them
    /// differently from how they were read here.
    /// </summary>
    public string[] HostArguments { get; }

    /// <summary>What is wrong with the command line, or null. It does not repeat a value, which may be a secret.</summary>
    public string? Problem { get; }

    /// <summary>Whether the command line asks for the list of options.</summary>
    public bool HelpRequested => _result.Action is HelpAction;

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>What was read; <see cref="Problem"/> says when it cannot be used.</returns>
    public static CommandLineSettings Parse(string[] args)
    {
        List<string> own = new(args.Length);
        List<string> host = [];
        HashSet<string> switchedOn = new(StringComparer.Ordinal);
        HashSet<string> withoutValue = new(StringComparer.Ordinal);
        string? misused = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                continue;
            }

            var equals = arg.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? arg : arg[..equals];
            var value = equals < 0 ? null : arg[(equals + 1)..];
            var next = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;

            if (OwnOptionBeforeColon(name) is { } option)
            {
                misused ??= $"{option} takes its value after a space or '=', not ':'.";
            }
            else if (IsForHost(name))
            {
                if (value is null && next is not null)
                {
                    value = args[++i];
                }

                if (SettingText.Clean(value) is null)
                {
                    // A --Section:Key name is not repeated: a mistyped option can hold a secret after its colon.
                    misused ??= s_hostOptions.Contains(name) ? NeedsValue(name) : "A --Section:Key setting needs a value.";
                }
                else
                {
                    host.Add($"{name}={value}");
                }
            }
            else if (IsSwitch(name))
            {
                if (value is null && bool.TryParse(next, out _))
                {
                    value = args[++i];
                }

                if (!bool.TryParse(value ?? "true", out var on))
                {
                    misused ??= $"{name} takes true or false.";
                }
                else if (on)
                {
                    switchedOn.Add(name);
                }
                else
                {
                    switchedOn.Remove(name);
                }
            }
            else if (TakesValue(name))
            {
                if (value is null && next is not null)
                {
                    value = args[++i];
                }

                if (value is null && !s_settings.ContainsKey(name))
                {
                    withoutValue.Add(name);
                    continue;
                }

                value ??= "true";
                if (SettingText.Clean(value) is null)
                {
                    // It would hide the variable and then count as not set, so --readonly= would turn read-only off.
                    misused ??= $"{name} was given an empty value.";
                }
                else
                {
                    own.Add($"{name}={value}");
                }
            }
            else
            {
                own.Add(arg);
            }
        }

        // The library drops a leading [word] without saying anything, whatever it is.
        if (own is [['[', ..], ..])
        {
            misused ??= Stray;
        }

        return new CommandLineSettings(s_parser.Root.Parse(own, s_configuration), switchedOn, withoutValue, [.. host], misused);
    }

    /// <summary>Whether a command or launch option was given.</summary>
    /// <param name="option">The option's name, such as <c>--doctor</c>.</param>
    /// <returns>True when it is there; for a switch, when it was not last set to <c>false</c>.</returns>
    public bool Has(string option)
        => _switchedOn.Contains(option) || _withoutValue.Contains(option) || _result.GetResult(s_parser.Options[option]) is OptionResult { Implicit: false };

    /// <summary>Every value given to a command option, in order.</summary>
    /// <param name="option">The option's name.</param>
    /// <returns>The values; empty when the option is absent or has none.</returns>
    public IReadOnlyList<string> Values(string option)
        => _result.GetResult(s_parser.Options[option]) is OptionResult { Implicit: false } given
            ? [.. given.Tokens.Select(static token => token.Value)]
            : [];

    /// <summary>The value of a command option that must have one when it is there.</summary>
    /// <param name="option">The option's name.</param>
    /// <returns>The last value given, or null when the option is absent.</returns>
    /// <exception cref="ArgumentException">The option was written without a value.</exception>
    public string? Text(string option)
    {
        if (_withoutValue.Contains(option))
        {
            throw new ArgumentException(NeedsValue(option));
        }

        return Values(option) is [.., var last] ? last : null;
    }

    /// <summary>What the options ask of the invite link.</summary>
    /// <returns>The request. An option written without its value is in <see cref="Problem"/>.</returns>
    public InviteCommand.Request InviteRequest()
        => new(
            Values(ApplicationIdOption) is [.., var applicationId] ? applicationId : null,
            Values(GuildOption) is [.., var guildId] ? guildId : null,
            Values(GroupsOption),
            Has(IncludeOptionalOption),
            Has(CommandsOption));

    /// <summary>The last value of a host option or <c>--Section:Key</c> setting on the command line.</summary>
    /// <param name="key">The name without its dashes, such as <c>contentRoot</c>; case does not matter, as to .NET.</param>
    /// <returns>The value, or null when it was not given.</returns>
    public string? HostValue(string key)
    {
        for (var i = HostArguments.Length - 1; i >= 0; i--)
        {
            var argument = HostArguments[i].AsSpan(2);
            if (argument.Length > key.Length && argument[key.Length] == '=' && argument.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                return argument[(key.Length + 1)..].ToString();
            }
        }

        return null;
    }

    /// <summary>
    /// A lookup that answers from the command-line options first and from <paramref name="getEnvironmentVariable"/> otherwise. A
    /// variable whose setting is on the command line in .NET's own form answers nothing, because the command line wins.
    /// </summary>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <returns>The combined lookup, used wherever the program reads a setting by its variable name.</returns>
    public Func<string, string?> Over(Func<string, string?> getEnvironmentVariable)
        => name => _values.TryGetValue(name, out var value) ? value : IsGivenToHost(name) ? null : getEnvironmentVariable(name);

    /// <summary>Writes the list of options.</summary>
    /// <param name="output">Where it is written.</param>
    public void WriteHelp(TextWriter output) => _result.Invoke(new InvocationConfiguration { Output = output });

    /// <summary>Whether the setting a variable stands for is among the host's arguments.</summary>
    /// <param name="variable">The environment variable's name.</param>
    /// <returns>True when its key, or a part of it, is on the command line.</returns>
    private bool IsGivenToHost(string variable)
    {
        if (!ConfigurationExtensions.Keys.TryGetValue(variable, out var key))
        {
            return false;
        }

        foreach (var argument in HostArguments)
        {
            var rest = argument.AsSpan(2);
            if (rest.Length > key.Length && rest[key.Length] is '=' or ':' && rest.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a name is one of our options that takes a value.</summary>
    /// <param name="name">The argument up to any <c>=</c>.</param>
    /// <returns>True for a setting or a command option that is not a switch.</returns>
    private static bool TakesValue(string name) => s_parser.Options.TryGetValue(name, out var option) && option is not Option<bool>;

    /// <summary>Whether a name is one of our switches.</summary>
    /// <param name="name">The argument up to any <c>=</c>.</param>
    /// <returns>True for a command option that takes no value.</returns>
    private static bool IsSwitch(string name) => s_parser.Options.TryGetValue(name, out var option) && option is Option<bool>;

    /// <summary>One of our options written as <c>--name:value</c>, which the library would accept and .NET would otherwise be given.</summary>
    /// <param name="name">The argument up to any <c>=</c>.</param>
    /// <returns>The option's name without the colon and what follows it, or null.</returns>
    private static string? OwnOptionBeforeColon(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && s_parser.Options.ContainsKey(name[..colon]) ? name[..colon] : null;
    }

    /// <summary>Whether an option is .NET's to read: one of the host options, or its <c>--Section:Key</c> configuration syntax.</summary>
    /// <param name="name">The argument up to any <c>=</c>.</param>
    /// <returns>True when the library must not see it.</returns>
    private static bool IsForHost(string name)
        => name.StartsWith("--", StringComparison.Ordinal) && (name.Contains(':', StringComparison.Ordinal) || s_hostOptions.Contains(name));

    /// <summary>Declares every option to the library.</summary>
    /// <returns>The command and its options by name.</returns>
    private static (RootCommand Root, FrozenDictionary<string, Option> Options) Build()
    {
        var root = new RootCommand(
            "An MCP server for Discord. With no command it starts the server. Every CHORDLY_ setting is also an option; with no value it "
            + "means true, and it wins over the variable. .NET's own --Section:Key=value settings and --urls, --environment, "
            + "--contentRoot and --applicationName work too.");

        // The library's own version text is replaced by ours, and its [suggest] and [diagram] directives would echo arguments.
        root.Options.Remove(root.Options.OfType<VersionOption>().Single());
        root.Directives.Clear();

        // /h and /? are paths on Linux, not requests for help.
        var helpOption = root.Options.OfType<HelpOption>().Single();
        helpOption.Aliases.Remove("/h");
        helpOption.Aliases.Remove("/?");

        Dictionary<string, Option> options = new(StringComparer.Ordinal);
        foreach (var (name, value, help) in s_commandTable)
        {
            options[name] = value is null ? new Option<bool>(name) { Description = help } : Valued(name, value, help);
            root.Options.Add(options[name]);
        }

        foreach (var (name, variable) in s_settings.OrderBy(static setting => setting.Key, StringComparer.Ordinal))
        {
            options[name] = Valued(name, "value", $"{Known[variable]} ({variable})");
            root.Options.Add(options[name]);
        }

        return (root, options.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>An option that takes a value. It accepts repeats, so that the last one can win.</summary>
    /// <param name="name">The option's name.</param>
    /// <param name="value">What <c>--help</c> calls the value.</param>
    /// <param name="help">What <c>--help</c> says.</param>
    /// <returns>The option.</returns>
    private static Option<string[]> Valued(string name, string value, string help)
        => new(name) { Arity = ArgumentArity.ZeroOrMore, HelpName = value, Description = help };

    /// <summary>What to say about arguments the library could not place. Its own messages quote them, and one may be a token.</summary>
    /// <param name="result">The arguments as the library read them.</param>
    /// <returns>The problem, or null.</returns>
    private static string? Unknown(ParseResult result)
    {
        if (result.UnmatchedTokens.FirstOrDefault(static token => token.StartsWith("--", StringComparison.Ordinal)) is { } option)
        {
            var equals = option.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? option : option[..equals];
            var what = IsPrintableName(name)
                ? $"Unknown option '{name}'."
                : "An argument starts with -- but is not an option (it is not shown, in case it holds a secret).";
            return what + " A setting is its CHORDLY_ variable without the prefix, in lower case with dashes (only that spelling works), "
                + "for example --discord-token-file for CHORDLY_DISCORD_TOKEN_FILE (see the README). --help lists the options.";
        }

        if (result.UnmatchedTokens.Count > 0)
        {
            return Stray;
        }

        return result.Errors.Count == 0 ? null : "The command line could not be read. --help lists the options.";
    }

    /// <summary>
    /// Whether an unknown option looks enough like a mistyped name to be shown. A longer one, or one with other characters, may be
    /// a token that was joined to its option (as in one argument <c>"--discord-token abc"</c>).
    /// </summary>
    /// <param name="name">The argument up to any <c>=</c>.</param>
    /// <returns>True when it is short, only letters, digits, dashes and underscores, and no token stuck to its option.</returns>
    private static bool IsPrintableName(string name)
    {
        if (name.Length > 40 || HasTokenStuckOn(name, "--discord-token") || HasTokenStuckOn(name, "--http-token"))
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether a name is a token option with something as long as a token written onto it.</summary>
    /// <param name="name">The unknown name.</param>
    /// <param name="option">The option that takes a token.</param>
    /// <returns>True when the rest of the name could be a token.</returns>
    private static bool HasTokenStuckOn(string name, string option)
        => name.Length - option.Length >= SettingText.ShortestSecret && name.StartsWith(option, StringComparison.Ordinal);

    /// <summary>The problem when an option of the invite link was written without its value.</summary>
    /// <param name="withoutValue">The command options that need a value and have none.</param>
    /// <returns>The problem, or null.</returns>
    private static string? InviteValueMissing(HashSet<string> withoutValue)
    {
        foreach (var name in (ReadOnlySpan<string>)[ApplicationIdOption, GuildOption, GroupsOption])
        {
            if (withoutValue.Contains(name))
            {
                return NeedsValue(name);
            }
        }

        return null;
    }

    /// <summary>The message for an option that is missing its value.</summary>
    /// <param name="option">The option's name.</param>
    /// <returns>The message.</returns>
    private static string NeedsValue(string option) => $"{option} needs a value.";
}
