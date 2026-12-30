using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Server;

/// <summary>The <c>widget</c> argument of <c>edit_server</c>.</summary>
public sealed record WidgetSettings(
    [property: Description("Whether the widget is on")] bool? Enabled = null,
    [property: Description("Channel its invite points at (empty for none)")] string? ChannelId = null)
{
    /// <summary>Turns the widget settings the tool was given into the request body, refusing an empty change or a bad channel ID.</summary>
    /// <returns>The body to send. It holds only what was given, because Discord takes a null as a wish to clear.</returns>
    internal JsonObject ToBody()
    {
        if (Enabled is null && ChannelId is null)
        {
            throw new McpException("widget needs at least one of enabled or channelId.");
        }

        var body = new JsonObject();
        body.Set("enabled", Enabled);
        if (ChannelId is not null)
        {
            body["channel_id"] = Snowflake<ChannelKind>.Optional(ChannelId, "widget.channelId")?.ToString(CultureInfo.InvariantCulture);
        }

        return body;
    }
}

/// <summary>One channel on the welcome screen.</summary>
public sealed record WelcomeChannel(
    [property: Description("Channel ID")] string ChannelId,
    [property: Description("What the channel is for (shown to new members)")] string Description,
    [property: Description("Unicode emoji shown next to it")] string? EmojiName = null,
    [property: Description("ID of a custom emoji shown next to it")] string? EmojiId = null);

/// <summary>The <c>welcomeScreen</c> argument of <c>edit_server</c>.</summary>
public sealed record WelcomeScreenSettings(
    [property: Description("Whether the welcome screen is on")] bool? Enabled = null,
    [property: Description("Text shown at the top")] string? Description = null,
    [property: Description("The channels, replacing the current list (up to 5)")] WelcomeChannel[]? Channels = null)
{
    /// <summary>Turns the welcome screen the tool was given into the request body, refusing an empty change or more than 5 channels.</summary>
    /// <returns>The body to send. It holds only what was given: a null for the channels takes all of them away (finding F-051).</returns>
    internal JsonObject ToBody()
    {
        if (Enabled is null && Description is null && Channels is null)
        {
            throw new McpException("welcomeScreen needs at least one of enabled, description or channels.");
        }

        if (Channels is { Length: > 5 })
        {
            throw new McpException("welcomeScreen.channels can list at most 5 channels.");
        }

        var body = new JsonObject();
        body.Set("enabled", Enabled);
        body.Set("description", Description);
        if (Channels is not null)
        {
            ToolArguments.RequireEntries(Channels, "welcomeScreen.channels", "a channel with channelId and description");
            var channels = new JsonArray();
            foreach (var channel in Channels)
            {
                channels.Add((JsonNode)Channel(channel));
            }

            body["welcome_channels"] = channels;
        }

        return body;
    }

    /// <summary>One channel in the form Discord takes.</summary>
    /// <param name="channel">The channel the tool was given.</param>
    /// <returns>The object for the list.</returns>
    private static JsonObject Channel(WelcomeChannel channel)
    {
        ToolArguments.RequireText(channel.Description, "welcomeScreen.channels.description");
        return new JsonObject
        {
            ["channel_id"] = SnowflakeParser.Require(channel.ChannelId, "welcomeScreen.channels.channelId").ToString(CultureInfo.InvariantCulture),
            ["description"] = channel.Description,
            ["emoji_id"] = SnowflakeParser.Optional(channel.EmojiId, "welcomeScreen.channels.emojiId")?.ToString(CultureInfo.InvariantCulture),
            ["emoji_name"] = string.IsNullOrWhiteSpace(channel.EmojiName) ? null : channel.EmojiName,
        };
    }
}

/// <summary>The <c>onboarding</c> argument of <c>edit_server</c>.</summary>
public sealed record OnboardingSettings(
    [property: Description("Whether onboarding is on")] bool? Enabled = null,
    [property: Description("default or advanced")] string? Mode = null,
    [property: Description("Comma-separated IDs of the channels every new member sees")] string? DefaultChannelIds = null)
{
    /// <summary>Turns the onboarding settings the tool was given into Discord's options, refusing an empty change.</summary>
    /// <returns>The options to send.</returns>
    internal Options ToOptions()
    {
        if (Enabled is null && Mode is null && DefaultChannelIds is null)
        {
            throw new McpException("onboarding needs at least one of enabled, mode or defaultChannelIds.");
        }

        return new Options(
            Enabled,
            Mode is null ? null : ToolArguments.Choice(Mode, "onboarding.mode", ("default", GuildOnboardingMode.Default), ("advanced", GuildOnboardingMode.Advanced)),
            DefaultChannelIds is null ? null : ToolArguments.Ids(DefaultChannelIds, "onboarding.defaultChannelIds"));
    }

    internal sealed record Options(bool? Enabled, GuildOnboardingMode? Mode, IEnumerable<ulong>? DefaultChannelIds)
    {
        /// <summary>Copies the settings into Discord's edit options.</summary>
        /// <param name="options">The options to fill.</param>
        public void ApplyTo(GuildOnboardingOptions options)
        {
            options.Enabled = Enabled;
            options.Mode = Mode;
            options.DefaultChannelIds = DefaultChannelIds;
        }
    }
}

/// <summary>The <c>incidentActions</c> argument of <c>edit_server</c>: pause invites or direct messages while a raid is dealt with.</summary>
public sealed record IncidentActionSettings(
    [property: Description("Pause creating and using invites until this ISO 8601 time (at most 24 hours ahead); an empty string lifts the pause")] string? InvitesDisabledUntil = null,
    [property: Description("Pause direct messages between members until this ISO 8601 time (at most 24 hours ahead); an empty string lifts the pause")] string? DmsDisabledUntil = null)
{
    /// <summary>Turns the settings the tool was given into the request body, refusing an empty change or a bad time.</summary>
    /// <returns>The body to send.</returns>
    internal JsonObject ToBody()
    {
        if (InvitesDisabledUntil is null && DmsDisabledUntil is null)
        {
            throw new McpException("incidentActions needs at least one of invitesDisabledUntil or dmsDisabledUntil.");
        }

        var body = new JsonObject();
        Add(body, "invites_disabled_until", InvitesDisabledUntil, nameof(InvitesDisabledUntil));
        Add(body, "dms_disabled_until", DmsDisabledUntil, nameof(DmsDisabledUntil));
        return body;
    }

    /// <summary>Adds one time to the body: null leaves it out, an empty string lifts the pause, anything else is read as a time.</summary>
    /// <param name="body">The body being built.</param>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The time text given.</param>
    /// <param name="name">The argument name for error messages.</param>
    private static void Add(JsonObject body, string key, string? value, string name)
    {
        if (value is null)
        {
            return;
        }

        body[key] = value.Trim().Length == 0 ? null : IsoTime.Parse(value, "incidentActions." + char.ToLowerInvariant(name[0]) + name[1..]).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
}
