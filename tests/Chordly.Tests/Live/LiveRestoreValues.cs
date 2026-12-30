using System.Text.RegularExpressions;

namespace Chordly.Tests.Live;

/// <summary>A value that is set. Where one of these is null, the setting is left alone.</summary>
/// <param name="Value">What the setting should be; null or empty stands for nothing.</param>
/// <typeparam name="T">The kind of value.</typeparam>
internal sealed record Wanted<T>(T Value);

/// <summary>One channel the welcome screen should show.</summary>
/// <param name="Channel">The channel's name.</param>
/// <param name="Description">The line shown with it.</param>
/// <param name="Emoji">A Unicode emoji, <c>:name:</c> for one of the server's own, or null.</param>
internal sealed record WantedWelcomeChannel(string Channel, string Description, string? Emoji);

/// <summary>
/// How the test server should be set up, read from the <c>CHORDLY_LIVE_SERVER_</c> variables that
/// <c>.github/workflows/restore-live-server.yml</c> sets from the repository's variables. A variable that is not set or is empty
/// leaves its setting alone, and <c>none</c> means that the setting is empty. Channels are named, never numbered.
/// </summary>
internal sealed partial class LiveRestoreValues
{
    public const string Prefix = "CHORDLY_LIVE_SERVER_";

    private const string None = "none";

    /// <summary>The system channel messages that can be hidden, in the order of their bits, in the words <c>edit_server</c> takes.</summary>
    private static readonly string[] s_flags =
        ["join_messages", "boost_messages", "setup_tips", "join_sticker_buttons", "role_subscription_messages", "role_subscription_sticker_buttons"];

    /// <summary>Each channel setting: its variable and Discord's name for it.</summary>
    private static readonly (string Variable, string Field)[] s_channelSettings =
    [
        ("SYSTEM_CHANNEL", "system_channel_id"), ("RULES_CHANNEL", "rules_channel_id"), ("UPDATES_CHANNEL", "public_updates_channel_id"),
        ("AFK_CHANNEL", "afk_channel_id"), ("SAFETY_ALERTS_CHANNEL", "safety_alerts_channel_id"),
    ];

    /// <summary>Each picture: its variable and Discord's name for it.</summary>
    private static readonly (string Variable, string Field)[] s_pictureSettings =
        [("ICON", "icon"), ("SPLASH", "splash"), ("BANNER", "banner"), ("DISCOVERY_SPLASH", "discovery_splash"), ("HOME_HEADER", "home_header")];

    private readonly Func<string, string?> _environment;
    private readonly List<string> _read = [];
    private readonly List<string> _unset = [];
    private readonly List<string> _problems = [];

    private LiveRestoreValues(Func<string, string?> environment) => _environment = environment;

    /// <summary>Text settings of the server itself, under Discord's names.</summary>
    public Dictionary<string, string?> Texts { get; } = new(StringComparer.Ordinal);

    /// <summary>Number settings of the server itself, under Discord's names.</summary>
    public Dictionary<string, int> Numbers { get; } = new(StringComparer.Ordinal);

    public Wanted<bool>? BoostBar { get; private set; }

    /// <summary>Channel settings of the server: the channel's name, or null for no channel, under Discord's names.</summary>
    public Dictionary<string, string?> Channels { get; } = new(StringComparer.Ordinal);

    /// <summary>Pictures of the server, or null for no picture, under Discord's names.</summary>
    public Dictionary<string, byte[]?> Pictures { get; } = new(StringComparer.Ordinal);

    public Wanted<bool>? Widget { get; private set; }

    public Wanted<string?>? WidgetChannel { get; private set; }

    public Wanted<bool>? WelcomeScreen { get; private set; }

    public Wanted<string?>? WelcomeDescription { get; private set; }

    public Wanted<IReadOnlyList<WantedWelcomeChannel>>? WelcomeChannels { get; private set; }

    public Wanted<bool>? Onboarding { get; private set; }

    public Wanted<int>? OnboardingMode { get; private set; }

    public Wanted<IReadOnlyList<string>>? OnboardingChannels { get; private set; }

    /// <summary>Whether running pauses of invites and direct messages are to be lifted.</summary>
    public bool LiftPauses { get; private set; }

    /// <summary>The test bot's nickname in the server.</summary>
    public Wanted<string?>? BotNickname { get; private set; }

    /// <summary>Every variable that is looked for, without its prefix.</summary>
    public IReadOnlyList<string> Variables => _read;

    /// <summary>The variables that are not set, without their prefix.</summary>
    public IReadOnlyList<string> Unset => _unset;

    /// <summary>Reads and checks every variable.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The values.</returns>
    /// <exception cref="LiveRestoreException">One or more variables hold something they cannot. No value is repeated.</exception>
    public static LiveRestoreValues Read(Func<string, string?> environment)
    {
        var values = new LiveRestoreValues(environment);
        values.ReadServer();
        values.ReadSections();
        return values._problems.Count == 0
            ? values
            : throw new LiveRestoreException("Nothing was changed. " + string.Join(" ", values._problems));
    }

    /// <summary>The variable that names the channel for one of the server's channel settings.</summary>
    /// <param name="field">Discord's name for the setting.</param>
    /// <returns>The variable, with its prefix.</returns>
    internal static string ChannelVariable(string field) => Prefix + s_channelSettings.First(setting => setting.Field == field).Variable;

    /// <summary>The media type of a picture, told from how it starts.</summary>
    /// <param name="bytes">The file.</param>
    /// <returns>The type, or null when this is no PNG, JPEG or GIF.</returns>
    internal static string? ImageType(ReadOnlySpan<byte> bytes)
        => bytes.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']) ? "image/png"
            : bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
            : bytes.StartsWith("GIF8"u8) ? "image/gif"
            : null;

    /// <summary>A picture as Discord takes it.</summary>
    /// <param name="bytes">A file that <see cref="ImageType"/> knows.</param>
    /// <returns>The data URI.</returns>
    internal static string DataUri(ReadOnlySpan<byte> bytes) => $"data:{ImageType(bytes)};base64,{Convert.ToBase64String(bytes)}";

    /// <summary>Reads the settings on the server itself.</summary>
    private void ReadServer()
    {
        if (Raw("NAME") is { } name)
        {
            Check("NAME", name != None && name.Length is >= 2 and <= 100, "must be 2 to 100 characters");
            Texts["name"] = name;
        }

        if (Raw("DESCRIPTION") is { } description)
        {
            Texts["description"] = NoneIsNull(description);
        }

        if (Raw("LOCALE") is { } locale)
        {
            Check("LOCALE", Locale().IsMatch(locale), "must be a locale such as en-US");
            Texts["preferred_locale"] = locale;
        }

        Number("VERIFICATION_LEVEL", "verification_level", ("none", 0), ("low", 1), ("medium", 2), ("high", 3), ("very_high", 4));
        Number("NOTIFICATIONS", "default_message_notifications", ("all_messages", 0), ("only_mentions", 1));
        Number("CONTENT_FILTER", "explicit_content_filter", ("disabled", 0), ("members_without_roles", 1), ("all_members", 2));
        Number("AFK_TIMEOUT", "afk_timeout", ("60", 60), ("300", 300), ("900", 900), ("1800", 1800), ("3600", 3600));
        BoostBar = Switch("BOOST_BAR");
        ReadFlags();
        foreach (var (variable, field) in s_channelSettings)
        {
            if (Raw(variable) is { } channel)
            {
                Channels[field] = ChannelName(channel);
            }
        }

        foreach (var (variable, field) in s_pictureSettings)
        {
            if (Raw(variable) is { } picture)
            {
                Pictures[field] = picture == None ? null : Picture(variable, picture);
            }
        }
    }

    /// <summary>Reads the widget, the welcome screen, onboarding, the pauses and the bot's nickname.</summary>
    private void ReadSections()
    {
        Widget = Switch("WIDGET");
        WidgetChannel = Raw("WIDGET_CHANNEL") is { } widget ? new(ChannelName(widget)) : null;
        WelcomeScreen = Switch("WELCOME_SCREEN");
        if (Raw("WELCOME_DESCRIPTION") is { } welcome)
        {
            Check("WELCOME_DESCRIPTION", welcome.Length <= 140, "can be 140 characters at most");
            WelcomeDescription = new(NoneIsNull(welcome));
        }

        ReadWelcomeChannels();
        Onboarding = Switch("ONBOARDING");
        if (Raw("ONBOARDING_MODE") is { } mode)
        {
            Check("ONBOARDING_MODE", mode is "default" or "advanced", "must be default or advanced");
            OnboardingMode = new(mode == "advanced" ? 1 : 0);
        }

        if (Raw("ONBOARDING_CHANNELS") is { } channels)
        {
            OnboardingChannels = new(channels == None
                ? []
                : [.. channels.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(channel => channel.TrimStart('#'))]);
        }

        if (Raw("PAUSES") is { } pauses)
        {
            Check("PAUSES", pauses == None, "can only be none");
            LiftPauses = true;
        }

        if (Raw("BOT_NICKNAME") is { } nickname)
        {
            Check("BOT_NICKNAME", nickname.Length <= 32, "can be 32 characters at most");
            BotNickname = new(NoneIsNull(nickname));
        }
    }

    /// <summary>Reads which messages of the system channel are hidden.</summary>
    private void ReadFlags()
    {
        if (Raw("SYSTEM_CHANNEL_FLAGS") is not { } flags)
        {
            return;
        }

        var bits = 0;
        foreach (var word in flags == None ? [] : flags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var bit = Array.IndexOf(s_flags, word);
            Check("SYSTEM_CHANNEL_FLAGS", bit >= 0, "must be none or a comma-separated list of " + string.Join(", ", s_flags));
            bits |= bit >= 0 ? 1 << bit : 0;
        }

        Numbers["system_channel_flags"] = bits;
    }

    /// <summary>Reads the welcome screen's channels, one on each line.</summary>
    private void ReadWelcomeChannels()
    {
        const string Variable = "WELCOME_CHANNELS";
        if (Raw(Variable) is not { } text)
        {
            return;
        }

        List<WantedWelcomeChannel> channels = [];
        foreach (var line in text == None ? [] : text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length is 2 or 3 && parts[0].Length > 0 && parts[1].Length is > 0 and <= 50)
            {
                channels.Add(new(parts[0].TrimStart('#'), parts[1], parts.Length == 3 && parts[2].Length > 0 ? parts[2] : null));
            }
            else
            {
                Check(Variable, false, "needs one line for each channel: name | description of 1 to 50 characters | emoji (optional)");
            }
        }

        Check(Variable, channels.Count <= 5, "can list 5 channels at most");
        WelcomeChannels = new(channels);
    }

    /// <summary>One variable's text.</summary>
    /// <param name="variable">The variable without its prefix.</param>
    /// <returns>The text without space around it, or null when the variable is not set or empty.</returns>
    private string? Raw(string variable)
    {
        _read.Add(variable);
        if (_environment(Prefix + variable)?.Trim() is { Length: > 0 } value)
        {
            return value;
        }

        _unset.Add(variable);
        return null;
    }

    /// <summary>Notes a rule that a variable breaks, once.</summary>
    /// <param name="variable">The variable without its prefix.</param>
    /// <param name="holds">Whether the rule holds.</param>
    /// <param name="rule">The rule, to follow the variable's name.</param>
    private void Check(string variable, bool holds, string rule)
    {
        var problem = $"{Prefix}{variable} {rule}.";
        if (!holds && !_problems.Contains(problem))
        {
            _problems.Add(problem);
        }
    }

    /// <summary>A text, or null for the word that stands for nothing.</summary>
    /// <param name="value">The variable's text.</param>
    /// <returns>The text or null.</returns>
    private static string? NoneIsNull(string value) => value == None ? null : value;

    /// <summary>A channel's name as Discord has it.</summary>
    /// <param name="value">The variable's text, which may start with a number sign.</param>
    /// <returns>The name, or null for no channel.</returns>
    private static string? ChannelName(string value) => value == None ? null : value.TrimStart('#');

    /// <summary>Reads a setting that is one of a few words, each standing for Discord's number.</summary>
    /// <param name="variable">The variable without its prefix.</param>
    /// <param name="field">Discord's name for the setting.</param>
    /// <param name="choices">The words and their numbers.</param>
    private void Number(string variable, string field, params (string Word, int Value)[] choices)
    {
        if (Raw(variable) is not { } word)
        {
            return;
        }

        var found = choices.Where(choice => choice.Word == word).ToList();
        Check(variable, found.Count == 1, "must be one of " + string.Join(", ", choices.Select(choice => choice.Word)));
        if (found.Count == 1)
        {
            Numbers[field] = found[0].Value;
        }
    }

    /// <summary>Reads a setting that is on or off.</summary>
    /// <param name="variable">The variable without its prefix.</param>
    /// <returns>The value, or null when it is not set.</returns>
    private Wanted<bool>? Switch(string variable)
    {
        if (Raw(variable) is not { } word)
        {
            return null;
        }

        Check(variable, word is "true" or "false", "must be true or false");
        return new(word == "true");
    }

    /// <summary>Reads a picture given as base64, with or without the start of a data URI.</summary>
    /// <param name="variable">The variable without its prefix.</param>
    /// <param name="value">Its text.</param>
    /// <returns>The file, or null when the text is no picture.</returns>
    private byte[]? Picture(string variable, string value)
    {
        var comma = value.StartsWith("data:", StringComparison.Ordinal) ? value.IndexOf(',', StringComparison.Ordinal) : -1;
        var bytes = new byte[(value.Length / 4 * 3) + 3];
        if (Convert.TryFromBase64Chars(value.AsSpan(comma + 1), bytes, out var length) && ImageType(bytes.AsSpan(0, length)) is not null)
        {
            return bytes.AsSpan(0, length).ToArray();
        }

        Check(variable, false, "must be none or a PNG, JPEG or GIF picture as base64");
        return null;
    }

    [GeneratedRegex(@"\A[a-z]{2,3}(-[A-Za-z0-9]{2,3})?\z")]
    private static partial Regex Locale();
}
