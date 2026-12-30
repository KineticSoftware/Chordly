using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;

namespace Chordly.Server;

/// <summary>
/// The body of an <c>edit_server</c> request and the names of what it changes. Each <c>Set</c> method checks its values and adds
/// the fields that were given; call them in the order the tool lists its arguments, which is the order the changes are reported in.
/// </summary>
internal sealed class ServerEdit
{
    /// <summary>The server pictures Discord only keeps for servers with the matching perk, with their names.</summary>
    private static readonly (string Key, string Label, string Needs)[] s_picturePerks =
    [
        ("splash", "invite splash", "the invite splash perk, boost level 1"),
        ("banner", "server banner", "the banner perk, boost level 2"),
        ("discovery_splash", "discovery splash", "a server listed in Server Discovery"),
        ("home_header", "home header", "a server with the feature for it"),
    ];

    private readonly List<string> _changes = [];

    /// <summary>The fields to send.</summary>
    public JsonObject Body { get; } = [];

    /// <summary>What the fields change, in words.</summary>
    public IReadOnlyList<string> Changes => _changes;

    /// <summary>Turns a list of system channel messages to hide into Discord's bit set.</summary>
    /// <param name="names">Comma-separated names; empty text hides nothing.</param>
    /// <returns>The flags as a number.</returns>
    internal static int SystemChannelFlagsOf(string names)
    {
        var flags = 0;
        foreach (var word in ToolArguments.EnumerateWords(names))
        {
            flags |= ToolArguments.Choice(
                word,
                "systemChannelFlags",
                ("join_messages", 1), ("boost_messages", 2), ("setup_tips", 4), ("join_sticker_buttons", 8), ("role_subscription_messages", 16), ("role_subscription_sticker_buttons", 32));
        }

        return flags;
    }

    /// <summary>The server's name and description.</summary>
    /// <param name="name">The new name, or null.</param>
    /// <param name="description">The new description, empty to clear it, or null.</param>
    public void SetProfile(string? name, string? description)
    {
        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
            ToolArguments.Range(name.Trim().Length, 2, 100, "name length");
            Add("name", name.Trim(), "name");
        }

        if (description is not null)
        {
            Add("description", description.Length == 0 ? null : description, "description");
        }
    }

    /// <summary>The settings on how strict the server is and what notifies.</summary>
    /// <param name="verificationLevel">The verification level's word, or null.</param>
    /// <param name="defaultNotifications">The default notification level's word, or null.</param>
    /// <param name="contentFilter">The content filter's word, or null.</param>
    public void SetModeration(string? verificationLevel, string? defaultNotifications, string? contentFilter)
    {
        if (verificationLevel is not null)
        {
            Add("verification_level", ToolArguments.Choice(verificationLevel, nameof(verificationLevel), ("none", 0), ("low", 1), ("medium", 2), ("high", 3), ("very_high", 4)), "verification level");
        }

        if (defaultNotifications is not null)
        {
            Add("default_message_notifications", ToolArguments.Choice(defaultNotifications, nameof(defaultNotifications), ("all_messages", 0), ("only_mentions", 1)), "default notifications");
        }

        if (contentFilter is not null)
        {
            Add("explicit_content_filter", ToolArguments.Choice(contentFilter, nameof(contentFilter), ("disabled", 0), ("members_without_roles", 1), ("all_members", 2)), "content filter");
        }
    }

    /// <summary>The AFK timeout and the channels the server gives a job; empty text clears a channel.</summary>
    /// <param name="afkTimeoutSeconds">Seconds before an idle member is moved, or null.</param>
    /// <param name="afkChannelId">The AFK channel, empty to clear it, or null.</param>
    /// <param name="systemChannelId">The system channel, empty to clear it, or null.</param>
    /// <param name="rulesChannelId">The rules channel, empty to clear it, or null.</param>
    /// <param name="publicUpdatesChannelId">The updates channel, empty to clear it, or null.</param>
    /// <param name="safetyAlertsChannelId">The safety alerts channel, empty to clear it, or null.</param>
    public void SetChannels(
        int? afkTimeoutSeconds, string? afkChannelId, string? systemChannelId, string? rulesChannelId, string? publicUpdatesChannelId, string? safetyAlertsChannelId)
    {
        if (afkTimeoutSeconds is { } timeout)
        {
            if (timeout is not (60 or 300 or 900 or 1800 or 3600))
            {
                throw new McpException("afkTimeoutSeconds must be 60, 300, 900, 1800 or 3600.");
            }

            Add("afk_timeout", timeout, "AFK timeout");
        }

        SetChannel("afk_channel_id", afkChannelId, nameof(afkChannelId), "AFK channel");
        SetChannel("system_channel_id", systemChannelId, nameof(systemChannelId), "system channel");
        SetChannel("rules_channel_id", rulesChannelId, nameof(rulesChannelId), "rules channel");
        SetChannel("public_updates_channel_id", publicUpdatesChannelId, nameof(publicUpdatesChannelId), "updates channel");
        SetChannel("safety_alerts_channel_id", safetyAlertsChannelId, nameof(safetyAlertsChannelId), "safety alerts channel");
    }

    /// <summary>The server's locale and whether it shows the boost progress bar.</summary>
    /// <param name="preferredLocale">The locale, or null.</param>
    /// <param name="premiumProgressBar">Whether the bar is shown, or null.</param>
    public void SetDisplay(string? preferredLocale, bool? premiumProgressBar)
    {
        if (preferredLocale is not null)
        {
            ToolArguments.RequireText(preferredLocale, nameof(preferredLocale));
            Add("preferred_locale", preferredLocale.Trim(), "locale");
        }

        if (premiumProgressBar is { } bar)
        {
            Add("premium_progress_bar_enabled", bar, "boost progress bar");
        }
    }

    /// <summary>Loads the server pictures that were given; empty text removes one.</summary>
    /// <param name="icon">The server's picture, or null.</param>
    /// <param name="splash">The invite splash, or null.</param>
    /// <param name="banner">The server banner, or null.</param>
    /// <param name="discoverySplash">The discovery splash, or null.</param>
    /// <param name="homeHeader">The home header, or null.</param>
    /// <param name="cancellationToken">Cancels a download.</param>
    /// <returns>A task that finishes when every picture is loaded.</returns>
    public async Task SetPicturesAsync(string? icon, string? splash, string? banner, string? discoverySplash, string? homeHeader, CancellationToken cancellationToken)
    {
        await SetPictureAsync("icon", icon, nameof(icon), "server icon", cancellationToken);
        await SetPictureAsync("splash", splash, nameof(splash), "invite splash", cancellationToken);
        await SetPictureAsync("banner", banner, nameof(banner), "server banner", cancellationToken);
        await SetPictureAsync("discovery_splash", discoverySplash, nameof(discoverySplash), "discovery splash", cancellationToken);
        await SetPictureAsync("home_header", homeHeader, nameof(homeHeader), "home header", cancellationToken);
    }

    /// <summary>The system channel messages to hide, replacing the whole set.</summary>
    /// <param name="systemChannelFlags">Comma-separated names, empty to hide none, or null.</param>
    public void SetSystemChannelMessages(string? systemChannelFlags)
    {
        if (systemChannelFlags is not null)
        {
            Add("system_channel_flags", SystemChannelFlagsOf(systemChannelFlags), "system channel messages");
        }
    }

    /// <summary>
    /// The pictures Discord did not keep: it answers 200 and leaves a picture unchanged when the server lacks the perk for it.
    /// </summary>
    /// <param name="answer">Discord's answer to the edit, or null.</param>
    /// <returns>Each such picture with what it needs.</returns>
    public List<string> IgnoredPictures(JsonNode? answer)
    {
        var ignored = new List<string>();
        foreach (var (key, label, needs) in s_picturePerks)
        {
            if (Body.TryGetPropertyValue(key, out var sent) && sent is not null && answer is not null && answer[key] is null)
            {
                ignored.Add($"{label} (needs {needs})");
            }
        }

        return ignored;
    }

    /// <summary>What <c>edit_server</c> says when it is done.</summary>
    /// <param name="serverName">The server's name from Discord's answer, or null.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="applied">What was changed.</param>
    /// <param name="ignored">The pictures Discord did not keep, or null.</param>
    /// <returns>The text.</returns>
    public static string Updated(string? serverName, GuildId guildId, List<string> applied, List<string>? ignored)
    {
        var answer = string.Create(CultureInfo.InvariantCulture, $"Updated server{(serverName is null ? string.Empty : $" **{serverName}**")} (ID: {guildId}): {string.Join(", ", applied)}.");
        return ignored is null or { Count: 0 }
            ? answer
            : answer + $" Discord did not apply the {string.Join(" or the ", ignored)}; the server probably lacks what it needs.";
    }

    /// <summary>Puts a field in the body and notes what it changes.</summary>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The value; null clears the setting.</param>
    /// <param name="label">What the field is, for the list of changes.</param>
    private void Add(string key, JsonNode? value, string label)
    {
        Body[key] = value;
        _changes.Add(label);
    }

    /// <summary>Adds a channel ID setting (system, rules, updates...); empty text clears it.</summary>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The channel ID text, empty to clear, or null to leave it.</param>
    /// <param name="parameter">The tool parameter name for error messages.</param>
    /// <param name="label">What the channel is, for the list of changes.</param>
    private void SetChannel(string key, string? value, string parameter, string label)
    {
        if (value is not null)
        {
            Add(key, value.Trim().Length == 0 ? null : SnowflakeParser.Require(value, parameter).ToString(CultureInfo.InvariantCulture), label);
        }
    }

    /// <summary>Loads one picture and adds it, if it was given.</summary>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The picture argument, or null.</param>
    /// <param name="parameter">The tool parameter name for error messages.</param>
    /// <param name="label">What the picture is, for the list of changes.</param>
    /// <param name="cancellationToken">Cancels a download.</param>
    /// <returns>A task that finishes when the picture is loaded.</returns>
    private async Task SetPictureAsync(string key, string? value, string parameter, string label, CancellationToken cancellationToken)
    {
        var picture = await PictureInput.LoadAsync(value, parameter, "server pictures", cancellationToken);
        if (picture.Given)
        {
            Add(key, picture.ToJson(), label);
        }
    }
}
