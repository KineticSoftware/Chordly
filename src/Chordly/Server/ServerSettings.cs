using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Server;

/// <summary>The <c>widget</c> argument of <c>edit_server</c>.</summary>
public sealed record WidgetSettings(
    [property: Description("Whether the widget is on")] bool Enabled,
    [property: Description("Channel its invite points at (empty or missing for none)")] string? ChannelId = null)
{
    /// <summary>Turns the widget settings the tool was given into Discord's options, refusing a bad channel ID.</summary>
    /// <returns>The options to send.</returns>
    internal Options ToOptions() => new(Enabled, Common.Snowflake<Common.ChannelKind>.Optional(ChannelId, "widget.channelId"));

    internal sealed record Options(bool Enabled, Common.Snowflake<Common.ChannelKind>? ChannelId)
    {
        /// <summary>Copies the settings into Discord's edit options.</summary>
        /// <param name="options">The options to fill.</param>
        public void ApplyTo(GuildWidgetSettingsOptions options)
        {
            options.Enabled = Enabled;
            options.ChannelId = ChannelId?.Value;
        }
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
    /// <summary>Turns the welcome screen the tool was given into Discord's options, refusing more than 5 channels.</summary>
    /// <returns>The options to send.</returns>
    internal Options ToOptions()
    {
        if (Channels is { Length: > 5 })
        {
            throw new McpException("welcomeScreen.channels can list at most 5 channels.");
        }

        if (Channels is not null)
        {
            ToolArguments.RequireEntries(Channels, "welcomeScreen.channels", "a channel with channelId and description");
        }

        var channels = Channels?.Select(c =>
        {
            ToolArguments.RequireText(c.Description, "welcomeScreen.channels.description");
            return new GuildWelcomeScreenChannelProperties(SnowflakeParser.Require(c.ChannelId, "welcomeScreen.channels.channelId"), c.Description)
            {
                EmojiName = string.IsNullOrWhiteSpace(c.EmojiName) ? null : c.EmojiName,
                EmojiId = SnowflakeParser.Optional(c.EmojiId, "welcomeScreen.channels.emojiId"),
            };
        }).ToArray();

        if (Enabled is null && Description is null && channels is null)
        {
            throw new McpException("welcomeScreen needs at least one of enabled, description or channels.");
        }

        return new Options(Enabled, Description, channels);
    }

    internal sealed record Options(bool? Enabled, string? Description, IEnumerable<GuildWelcomeScreenChannelProperties>? Channels)
    {
        /// <summary>Copies the settings into Discord's edit options.</summary>
        /// <param name="options">The options to fill.</param>
        public void ApplyTo(GuildWelcomeScreenOptions options)
        {
            options.Enabled = Enabled;
            options.Description = Description;
            options.WelcomeChannels = Channels;
        }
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
