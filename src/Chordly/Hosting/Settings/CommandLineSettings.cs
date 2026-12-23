using System.Collections.Frozen;
using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using Chordly.Access;
using Chordly.Hosting.Http;
using Chordly.Hosting.Setup;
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
/// Two things are done before the library reads the arguments. It takes whatever follows an option as its value, so an option that
/// has none is given one first. And the host's own arguments are kept from it.
/// </remarks>
internal sealed class CommandLineSettings
{
    public const string TransportOption = "--transport";
    public const string UrlOption = "--url";
    public const string NoStartupCheckOption = "--no-startup-check";
    public const string ApplicationIdOption = "--application-id";
    public const string GuildOption = "--guild";
    public const string GroupsOption = "--groups";
    public const string IncludeOptionalOption = "--include-optional";
    public const string CommandsOption = "--commands";

    private const string Prefix = "CHORDLY_";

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
        (DoctorCommand.Flag, null, "Check the setup, change nothing, then exit."),
        (ClientConfigCommand.Flag, "client", "Print settings for claude-code, claude-desktop, cursor or codex, then exit."),
        (InviteCommand.Flag, null, "Print a least-privilege invite link, then exit."),
        (ApplicationIdOption, "id", $"With {InviteCommand.Flag}: the application ID, if there is no token."),
        (GuildOption, "id", $"With {InviteCommand.Flag}: the server to invite the bot to."),
        (GroupsOption, "names", $"With {InviteCommand.Flag}: the tool groups, comma-separated."),
        (IncludeOptionalOption, null, $"With {InviteCommand.Flag}: add the permissions only some tools use."),
        (CommandsOption, null, $"With {InviteCommand.Flag}: add the applications.commands scope."),
        (TransportOption, "stdio|http", "How clients connect. The default is stdio."),
        (UrlOption, "url", "Where the HTTP server listens."),
        (NoStartupCheckOption, null, "Start without checking the token with Discord."),
        (HealthCheck.Flag, null, "Ask a running HTTP server whether it is healthy, then exit."),
        (PermissionDump.Flag, null, "Print each tool's permissions as JSON, then exit."),
        (BuildInfo.Flag, null, "Print the version, then exit."),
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
    private readonly HashSet<string> _withoutValue;
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <summary>Takes what the settings and the problem are from a parsed command line.</summary>
    /// <param name="result">The arguments as the library read them.</param>
    /// <param name="withoutValue">The command options that need a value and have none.</param>
    /// <param name="hostArguments">The command line for .NET's own configuration reader.</param>
    private CommandLineSettings(ParseResult result, HashSet<string> withoutValue, string[] hostArguments)
    {
        _result = result;
        _withoutValue = withoutValue;
        HostArguments = hostArguments;

        foreach (var (name, variable) in s_settings)
        {
            if (result.GetResult(s_parser.Options[name]) is OptionResult { Implicit: false } given)
            {
                // The last of a repeated option wins.
                _values[variable] = given.Tokens is [.., var last] ? last.Value : "true";
            }
        }

        Problem = Unknown(result) ?? InviteValueMissing(withoutValue);
    }

    /// <summary>What .NET's configuration reader is given, for the settings written in its own form (<c>--Discord:...</c>).</summary>
    public string[] HostArguments { get; }

    /// <summary>What is wrong with the command line, or null. It names an option but never repeats a value, which may be a secret.</summary>
    public string? Problem { get; }

    /// <summary>Whether the command line asks for the list of options.</summary>
    public bool HelpRequested => _result.Action is HelpAction;

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>What was read; <see cref="Problem"/> says when it cannot be used.</returns>
    public static CommandLineSettings Parse(string[] args)
    {
        List<string> own = new(args.Length);
        HashSet<string> withoutValue = new(StringComparer.Ordinal);

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--")
            {
                continue;
            }

            var equals = arg.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? arg : arg[..equals];
            var valueFollows = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);

            if (IsForHost(name))
            {
                if (equals < 0 && valueFollows)
                {
                    i++;
                }
            }
            else if (equals == arg.Length - 1 && TakesValue(name))
            {
                // After "--name=" the library would take the next argument too, so the empty value is written on its own.
                own.Add(name);
                own.Add(string.Empty);
            }
            else if (equals >= 0 || valueFollows)
            {
                own.Add(arg);
            }
            else if (s_settings.ContainsKey(name))
            {
                own.Add(name + "=true");
            }
            else if (TakesValue(name))
            {
                withoutValue.Add(name);
            }
            else
            {
                own.Add(arg);
            }
        }

        return new CommandLineSettings(s_parser.Root.Parse(own, s_configuration), withoutValue, ForHost(args));
    }

    /// <summary>Whether a command or launch option was given.</summary>
    /// <param name="option">The option's name, such as <c>--doctor</c>.</param>
    /// <returns>True when it is there, and for a switch when it is not set to <c>false</c>.</returns>
    public bool Has(string option)
    {
        if (_withoutValue.Contains(option))
        {
            return true;
        }

        var declared = s_parser.Options[option];
        return _result.GetResult(declared) is OptionResult { Implicit: false }
            && (declared is not Option<bool> flag || _result.GetValue(flag));
    }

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

    /// <summary>A lookup that answers from the command-line options first and from <paramref name="getEnvironmentVariable"/> otherwise.</summary>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <returns>The combined lookup, used wherever the program reads a setting by its variable name.</returns>
    public Func<string, string?> Over(Func<string, string?> getEnvironmentVariable)
        => name => _values.TryGetValue(name, out var value) ? value : getEnvironmentVariable(name);

    /// <summary>Writes the list of options.</summary>
    /// <param name="output">Where it is written.</param>
    public void WriteHelp(TextWriter output) => _result.Invoke(new InvocationConfiguration { Output = output });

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
            if (args[i + 1].StartsWith("--", StringComparison.Ordinal) && (Commands.Contains(args[i]) || s_settings.ContainsKey(args[i])))
            {
                read[i] = args[i] + "=true";
            }
        }

        return read;
    }

    /// <summary>Whether a name is one of our options that takes a value.</summary>
    /// <param name="name">The argument up to any <c>=</c>.</param>
    /// <returns>True for a setting or a command option that is not a switch.</returns>
    private static bool TakesValue(string name) => s_parser.Options.TryGetValue(name, out var option) && option is not Option<bool>;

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
            return $"Unknown option '{(equals < 0 ? option : option[..equals])}'. A setting is its CHORDLY_ variable without the prefix, in lower case with dashes "
                + "(only that spelling works), for example --discord-token-file for CHORDLY_DISCORD_TOKEN_FILE (see the README). --help lists the options.";
        }

        if (result.UnmatchedTokens.Count > 0)
        {
            return "An argument belongs to no option (it is not shown, in case it is a secret). A value goes right after its option, or is "
                + "attached with '='. --help lists the options.";
        }

        return result.Errors.Count == 0 ? null : "The command line could not be read. Give each option once. --help lists the options.";
    }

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
