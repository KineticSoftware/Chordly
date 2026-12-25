using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Events;

/// <summary>Creating a scheduled event, once or repeating.</summary>
internal static class EventCreation
{
    /// <summary>Checks the arguments of a new event.</summary>
    /// <param name="name">The name.</param>
    /// <param name="start">When it starts.</param>
    /// <param name="end">When it ends, or null.</param>
    /// <param name="entityType">stage, voice or external.</param>
    /// <param name="description">The description, or null.</param>
    /// <param name="channel">The voice or stage channel, or null.</param>
    /// <param name="location">Where an external event is, or null.</param>
    /// <param name="cover">The cover picture.</param>
    /// <returns>The event to create.</returns>
    public static GuildScheduledEventProperties Read(
        string? name, DateTimeOffset? start, DateTimeOffset? end, string? entityType, string? description, ChannelId? channel, string? location, Picture cover)
    {
        ToolArguments.RequireText(name, nameof(name));
        if (start is not { } startTime)
        {
            throw new McpException("scheduledStartTime is required when creating an event.");
        }

        if (entityType is null)
        {
            throw new McpException("entityType is required when creating an event: stage, voice or external.");
        }

        var type = ToolArguments.Choice(
            entityType, nameof(entityType),
            ("stage", GuildScheduledEventEntityType.StageInstance),
            ("voice", GuildScheduledEventEntityType.Voice),
            ("external", GuildScheduledEventEntityType.External));

        GuildScheduledEventProperties properties = new(name.Trim(), GuildScheduledEventPrivacyLevel.GuildOnly, startTime, type) { Description = description, Image = cover.Given && !cover.Image.Data.IsEmpty ? cover.Image : null };
        if (type == GuildScheduledEventEntityType.External)
        {
            if (string.IsNullOrWhiteSpace(location) || end is null)
            {
                throw new McpException("External events need both location and scheduledEndTime.");
            }

            properties.Metadata = new GuildScheduledEventMetadataProperties(location.Trim());
            properties.ScheduledEndTime = end;
        }
        else
        {
            properties.ChannelId = channel?.Value ?? throw new McpException("channelId is required for stage and voice events.");
            properties.ScheduledEndTime = end;
        }

        return properties;
    }

    /// <summary>Creates an event that happens once, after checking its channel.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="properties">The event.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new event.</returns>
    public static async Task<GuildScheduledEvent> CreateAsync(RestClient rest, GuildId guild, GuildScheduledEventProperties properties, string? reason, CancellationToken cancellationToken)
    {
        await CheckChannelAsync(rest, guild, properties, cancellationToken);
        return await rest.CreateGuildScheduledEventAsync(guild.Value, properties, ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>The request body of a repeating event. NetCord cannot send a recurrence rule, so it is built by hand.</summary>
    /// <param name="properties">The event.</param>
    /// <param name="location">Where an external event is, or null.</param>
    /// <param name="word">The repeat word; not "none".</param>
    /// <returns>The body.</returns>
    public static JsonObject RepeatingBody(GuildScheduledEventProperties properties, string? location, string word)
    {
        var body = new JsonObject
        {
            ["name"] = properties.Name,
            ["privacy_level"] = (int)GuildScheduledEventPrivacyLevel.GuildOnly,
            ["scheduled_start_time"] = EventTimes.Write(properties.ScheduledStartTime),
            ["entity_type"] = (int)properties.EntityType,
        };
        if (properties.Description is not null)
        {
            body["description"] = properties.Description;
        }

        if (properties.ScheduledEndTime is { } end)
        {
            body["scheduled_end_time"] = EventTimes.Write(end);
        }

        if (properties.ChannelId is { } channel)
        {
            body["channel_id"] = channel.ToString(CultureInfo.InvariantCulture);
        }

        if (location is not null)
        {
            body["entity_metadata"] = new JsonObject { ["location"] = location.Trim() };
        }

        if (properties.Image is { } cover)
        {
            body["image"] = new Picture(true, cover).ToJson();
        }

        body["recurrence_rule"] = RepeatRules.Rule(word, properties.ScheduledStartTime);
        return body;
    }

    /// <summary>Creates a repeating event, after checking its channel.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="properties">The event.</param>
    /// <param name="body">The body from <see cref="RepeatingBody"/>.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static async Task<JsonNode?> CreateRepeatingAsync(
        RestClient rest, GuildId guild, GuildScheduledEventProperties properties, JsonObject body, string? reason, CancellationToken cancellationToken)
    {
        await CheckChannelAsync(rest, guild, properties, cancellationToken);
        return await RawRest.SendAsync(rest, HttpMethod.Post, $"/guilds/{guild}/scheduled-events", body, ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>Checks the channel of an event that is held in one.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="properties">The event.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private static async Task CheckChannelAsync(RestClient rest, GuildId guild, GuildScheduledEventProperties properties, CancellationToken cancellationToken)
    {
        if (properties.ChannelId is { } channel && properties.EntityType != GuildScheduledEventEntityType.External)
        {
            await EventVoice.RequireAsync(rest, guild, new ChannelId(channel), cancellationToken);
        }
    }
}
