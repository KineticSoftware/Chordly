using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chordly.Configuration;
using Chordly.Hosting.Http;
using Chordly.Hosting.Settings;

namespace Chordly.Hosting.Setup;

/// <summary>
/// <c>--client-config &lt;client&gt;</c>: prints the settings an MCP client needs to run this server, built from the settings in force,
/// then exits (R-119). A token is never printed: a placeholder stands in its place, and a token file is named by its path without
/// being read. It makes no network call.
/// </summary>
internal static class ClientConfigCommand
{
    public const string Flag = "--client-config";

    private const string BotTokenPlaceholder = "YOUR_BOT_TOKEN";

    private const string HttpTokenPlaceholder = "YOUR_HTTP_TOKEN";

    /// <summary>What <c>dnx</c> is given to run this package, the same for every client.</summary>
    private const string Package = "Chordly --yes";

    private const string Clients = "claude-code, claude-desktop, cursor or codex";

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>What a shell takes as it is, without quotes.</summary>
    private static readonly SearchValues<char> s_plain = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.,:/=");

    /// <summary>Whether the command line asks for client settings instead of starting the server.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>True when the flag is present.</returns>
    public static bool IsRequested(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg == Flag || arg.StartsWith(Flag + "=", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Prints the settings for one client.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="settings">Reads a setting by its variable name, from the command line or the environment.</param>
    /// <param name="host">Settings written in the host's own form, such as <c>Discord__Tools__ReadOnly</c>.</param>
    /// <param name="output">Where the settings are written, ready to paste.</param>
    /// <param name="error">Where the notes and problems are written.</param>
    /// <param name="windows">Whether the Claude Code command is quoted for PowerShell rather than for a Unix shell.</param>
    /// <returns>The process exit code: 0 on success, 2 for bad arguments or a setting with a value of the wrong kind.</returns>
    public static int Run(string[] args, Func<string, string?> settings, IConfiguration host, TextWriter output, TextWriter error, bool windows)
    {
        LaunchOptions launch;
        try
        {
            launch = LaunchOptions.Parse(args, settings);
        }
        catch (ArgumentException ex)
        {
            error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }

        var client = ClientIn(args);
        if (client is not ("claude-code" or "claude-desktop" or "cursor" or "codex"))
        {
            error.WriteLine($"ERROR: {Flag} needs a client: {Clients}.");
            return 2;
        }

        var carried = Carried(host, launch.Transport);
        if (TypeProblem(settings, carried) is { } problem)
        {
            error.WriteLine($"ERROR: {problem}");
            return 2;
        }

        if (launch.Transport == TransportKind.Http)
        {
            if (client != "claude-code")
            {
                error.WriteLine("ERROR: only claude-code settings are printed for the HTTP transport. See docs/CLIENTS.md, or leave the transport at stdio.");
                return 2;
            }

            var guarded = SettingText.Clean(settings("CHORDLY_HTTP_TOKEN")) is not null || SettingText.Clean(settings("CHORDLY_HTTP_TOKEN_FILE")) is not null
                || SettingText.Clean(host["Discord:Http:Token"]) is not null;
            return Http(launch, guarded, output, error, windows);
        }

        var environment = Variables(settings);
        foreach (var (key, value) in carried)
        {
            environment.Add(($"Discord__{key.Replace(":", "__", StringComparison.Ordinal)}", value));
        }

        switch (client)
        {
            case "claude-code":
                ClaudeCode(environment, output, error, windows);
                break;
            case "codex":
                Codex(environment, output);
                error.WriteLine("Add this to ~/.codex/config.toml.");
                break;
            default:
                Json(environment, output);
                error.WriteLine(client == "cursor" ? "Add this to .cursor/mcp.json, or to ~/.cursor/mcp.json." : "Add this to claude_desktop_config.json.");
                break;
        }

        if (environment.Exists(static e => e.Value == BotTokenPlaceholder))
        {
            error.WriteLine($"Replace {BotTokenPlaceholder} with the bot token. It is never printed here.");
        }

        return 0;
    }

    /// <summary>The client named after the flag.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The name, or null when none was given.</returns>
    private static string? ClientIn(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == Flag)
            {
                return i + 1 < args.Length ? args[i + 1] : null;
            }

            if (args[i].StartsWith(Flag + "=", StringComparison.Ordinal))
            {
                return args[i][(Flag.Length + 1)..];
            }
        }

        return null;
    }

    /// <summary>The variables a client has to give a stdio server: every setting in force, with the token replaced.</summary>
    /// <param name="settings">Reads a setting by its variable name.</param>
    /// <returns>Name and value pairs, the bot token or its file first and the rest by name.</returns>
    private static List<(string Name, string Value)> Variables(Func<string, string?> settings)
    {
        List<(string Name, string Value)> environment = [];
        if (SettingText.Clean(settings("CHORDLY_DISCORD_TOKEN_FILE")) is { } file)
        {
            environment.Add(("CHORDLY_DISCORD_TOKEN_FILE", FullPath(file)));
        }
        else
        {
            environment.Add(("CHORDLY_DISCORD_TOKEN", BotTokenPlaceholder));
        }

        foreach (var name in CommandLineSettings.Known.Order(StringComparer.Ordinal))
        {
            // The token is placed above; the transport and the HTTP settings mean nothing to a server started over stdio.
            if (name is "CHORDLY_DISCORD_TOKEN" or "CHORDLY_DISCORD_TOKEN_FILE" or "CHORDLY_TRANSPORT" || name.AsSpan("CHORDLY_".Length).StartsWith("HTTP_", StringComparison.Ordinal))
            {
                continue;
            }

            if (SettingText.Clean(settings(name)) is { } value)
            {
                environment.Add((name, Located(name, value)));
            }
        }

        return environment;
    }

    /// <summary>
    /// The settings given in the host's own form that the server would read too. Tokens are left out, because nothing secret is
    /// printed, and so are the HTTP settings for a server started over stdio.
    /// </summary>
    /// <param name="host">The host's view of the environment and the command line.</param>
    /// <param name="transport">How the server is started.</param>
    /// <returns>Keys below <c>Discord</c> and their values, by key.</returns>
    private static List<(string Key, string Value)> Carried(IConfiguration host, TransportKind transport)
    {
        List<(string Key, string Value)> carried = [];
        foreach (var (key, value) in host.GetSection("Discord").AsEnumerable(makePathsRelative: true))
        {
            if (SettingText.Clean(value) is not { } text
                || key.Contains("Token", StringComparison.OrdinalIgnoreCase)
                || (transport == TransportKind.Stdio && key.StartsWith("Http:", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var path = key.EndsWith("File", StringComparison.OrdinalIgnoreCase) || key.EndsWith("Path", StringComparison.OrdinalIgnoreCase)
                || key.EndsWith("DataDirectory", StringComparison.OrdinalIgnoreCase);
            carried.Add((key, path ? FullPath(text) : text));
        }

        carried.Sort(static (a, b) => string.CompareOrdinal(a.Key, b.Key));
        return carried;
    }

    /// <summary>What is wrong with a value that is not the number or the true or false its setting takes.</summary>
    /// <param name="settings">Reads a setting by its variable name.</param>
    /// <param name="carried">The settings in the host's own form.</param>
    /// <returns>The problem, or null.</returns>
    private static string? TypeProblem(Func<string, string?> settings, List<(string Key, string Value)> carried)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(carried.Select(static c => KeyValuePair.Create($"Discord:{c.Key}", (string?)c.Value)))
            // No token is asked for, so no token file is opened.
            .AddDiscordEnvironmentAliases(name => name.Contains("TOKEN", StringComparison.Ordinal) ? null : settings(name))
            .Build();
        try
        {
            configuration.GetSection(ChordlyOptions.SectionName).Get<ChordlyOptions>();
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>A path in full, without a separator at its end: Windows PowerShell reads <c>\"</c> there as a quote.</summary>
    /// <param name="path">The path as written.</param>
    /// <returns>The full path.</returns>
    private static string FullPath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Writes a file or folder setting in full, because a client may start the server in another folder.</summary>
    /// <param name="name">The setting's variable name.</param>
    /// <param name="value">The value in force.</param>
    /// <returns>The full path for a path setting, otherwise the value.</returns>
    private static string Located(string name, string value)
        => name.EndsWith("_FILE", StringComparison.Ordinal) || name.EndsWith("_PATH", StringComparison.Ordinal) || name == "CHORDLY_DATA_DIR"
            ? FullPath(value)
            : value;

    /// <summary>Prints the <c>claude mcp add</c> command for a stdio server.</summary>
    /// <param name="environment">The variables to give the server.</param>
    /// <param name="output">Where the command is written.</param>
    /// <param name="error">Where the notes are written.</param>
    /// <param name="windows">Whether to quote for PowerShell.</param>
    private static void ClaudeCode(List<(string Name, string Value)> environment, TextWriter output, TextWriter error, bool windows)
    {
        var command = new StringBuilder("claude mcp add discord");
        foreach (var (name, value) in environment)
        {
            command.Append(" --env ");
            AppendWord(command, $"{name}={value}", windows);
        }

        output.WriteLine(command.Append(" -- dnx ").Append(Package).ToString());
        error.WriteLine($"Run this command{(windows ? " in PowerShell" : string.Empty)}. Claude Code keeps the settings.");

        // Windows PowerShell 5.1 hands a double quote, or a backslash before the closing quote it adds, to the program wrongly.
        if (windows && environment.Exists(static e => e.Value.Contains('"') || (e.Value.EndsWith('\\') && e.Value.Any(char.IsWhiteSpace))))
        {
            error.WriteLine("It needs PowerShell 7.3 or later: a value holds a double quote or ends in a backslash, which Windows PowerShell 5.1 changes.");
        }
    }

    /// <summary>Prints what a client needs for a server that is already running over HTTP.</summary>
    /// <param name="launch">How the server is started.</param>
    /// <param name="guarded">Whether the server asks for a bearer token.</param>
    /// <param name="output">Where the command is written.</param>
    /// <param name="error">Where the notes and problems are written.</param>
    /// <param name="windows">Whether to quote for PowerShell.</param>
    /// <returns>The process exit code.</returns>
    private static int Http(LaunchOptions launch, bool guarded, TextWriter output, TextWriter error, bool windows)
    {
        Uri address;
        try
        {
            address = new Uri(HealthCheck.Target(launch.HttpUrl), "/mcp");
        }
        catch (ArgumentException ex)
        {
            error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }

        var command = new StringBuilder("claude mcp add discord --transport http ");
        AppendWord(command, address.ToString(), windows);
        if (guarded)
        {
            command.Append(" --header ");
            AppendWord(command, $"Authorization: Bearer {HttpTokenPlaceholder}", windows);
        }

        output.WriteLine(command.ToString());
        error.WriteLine($"Run this command{(windows ? " in PowerShell" : string.Empty)} once the server is running.");
        if (guarded)
        {
            error.WriteLine($"Replace {HttpTokenPlaceholder} with the HTTP token. It is never printed here.");
        }

        return 0;
    }

    /// <summary>Appends one argument of a command, quoted when the shell would read it as something else.</summary>
    /// <param name="command">The command so far.</param>
    /// <param name="word">The argument.</param>
    /// <param name="windows">Whether to quote for PowerShell, where a backslash is an ordinary character.</param>
    private static void AppendWord(StringBuilder command, string word, bool windows)
    {
        if (word.Length > 0 && IsPlain(word, windows))
        {
            command.Append(word);
            return;
        }

        // Single quotes keep everything as written; only a single quote itself needs care, and each shell has its own way.
        command.Append('\'');
        if (!windows)
        {
            command.Append(word.Replace("'", "'\\''", StringComparison.Ordinal)).Append('\'');
            return;
        }

        // PowerShell also ends a single-quoted string at a typographic apostrophe, so each kind is doubled.
        foreach (var c in word)
        {
            command.Append(c);
            if (c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B')
            {
                command.Append(c);
            }
        }

        command.Append('\'');
    }

    /// <summary>Whether an argument can go on the command line without quotes.</summary>
    /// <param name="word">The argument.</param>
    /// <param name="windows">Whether the shell is PowerShell.</param>
    /// <returns>True when no character needs quoting.</returns>
    private static bool IsPlain(string word, bool windows)
    {
        foreach (var c in word)
        {
            // A comma makes a list in PowerShell, so it is only plain elsewhere.
            if (windows ? c == ',' || (c != '\\' && !s_plain.Contains(c)) : !s_plain.Contains(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Prints the JSON that Claude Desktop and Cursor read.</summary>
    /// <param name="environment">The variables to give the server.</param>
    /// <param name="output">Where the JSON is written.</param>
    private static void Json(List<(string Name, string Value)> environment, TextWriter output)
    {
        var variables = new JsonObject();
        foreach (var (name, value) in environment)
        {
            variables[name] = value;
        }

        var arguments = new JsonArray();
        foreach (var argument in Package.Split(' '))
        {
            arguments.Add((JsonNode)argument);
        }

        var server = new JsonObject { ["command"] = "dnx", ["args"] = arguments, ["env"] = variables };
        output.WriteLine(new JsonObject { ["mcpServers"] = new JsonObject { ["chordly"] = server } }.ToJsonString(s_json));
    }

    /// <summary>Prints the TOML that Codex reads.</summary>
    /// <param name="environment">The variables to give the server.</param>
    /// <param name="output">Where the TOML is written.</param>
    private static void Codex(List<(string Name, string Value)> environment, TextWriter output)
    {
        output.WriteLine("[mcp_servers.chordly]");
        output.WriteLine("command = \"dnx\"");
        output.WriteLine($"args = [\"{Package.Replace(" ", "\", \"", StringComparison.Ordinal)}\"]");
        output.WriteLine();
        output.WriteLine("[mcp_servers.chordly.env]");
        foreach (var (name, value) in environment)
        {
            output.WriteLine($"{name} = {TomlString(value)}");
        }
    }

    /// <summary>A TOML basic string. JSON's escapes will not do: they write an emoji as two halves, which TOML refuses.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The text in quotes, with quotes, backslashes and control characters escaped.</returns>
    private static string TomlString(string value)
    {
        var text = new StringBuilder("\"");
        foreach (var c in value)
        {
            if (c is '"' or '\\')
            {
                text.Append('\\').Append(c);
            }
            else if (char.IsControl(c))
            {
                text.Append("\\u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                text.Append(c);
            }
        }

        return text.Append('"').ToString();
    }
}
