using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Events;

[McpServerToolType]
[ToolGroup("Events")]
public sealed partial class EventTools(RestClient rest, GuildResolver guilds)
{
    private const string ChannelNote = "View Channels and Connect are needed when the event is in a voice or stage channel";
    private const string OwnEvents = "Create Events covers events the bot created itself; View Channels and Connect are needed when the event is in a voice or stage channel";
    private const int MaxUserList = 100;
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>
    /// Schedule a new event (leave eventId out; give name, scheduledStartTime and entityType voice, stage or external) or change one
    /// (give eventId and only what changes, including status to start, complete or cancel it). Voice and stage events need channelId;
    /// external events need location and scheduledEndTime. Give repeats to make it repeat (daily, weekdays, weekly, every_other_week, monthly or yearly, taken from the start time in UTC) or none to stop it. Not idempotent when it creates
    /// </summary>
    /// <param name="eventId">The scheduled event's ID to edit. Leave out to create one</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="name">Name of the event</param>
    /// <param name="scheduledStartTime">ISO 8601 timestamp for when the event starts, e.g. 2027-01-15T18:00:00Z</param>
    /// <param name="entityType">When creating: stage, voice or external</param>
    /// <param name="description">Description of the event</param>
    /// <param name="scheduledEndTime">ISO 8601 timestamp for when the event ends (required for external events)</param>
    /// <param name="channelId">Voice or stage channel ID (required for voice and stage events)</param>
    /// <param name="location">Location or link (required for external events)</param>
    /// <param name="status">When editing: scheduled, active (start it), completed or canceled</param>
    /// <param name="repeats">Make the event repeat: none, daily, weekdays, weekly, every_other_week, monthly or yearly</param>
    /// <param name="image">The event's cover image: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty removes it</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_event", Title = "Create or edit scheduled event", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.CreateEvents, Optional = Permissions.ManageEvents | Permissions.ViewChannel | Permissions.Connect, When = OwnEvents)]
    [Description("Schedule a new event (leave eventId out; give name, scheduledStartTime and entityType voice, stage or external) or change one (give eventId and only what changes, including status to start, complete or cancel it). " +
        "Voice and stage events need channelId; external events need location and scheduledEndTime. Give repeats to make it repeat (daily, weekdays, weekly, every_other_week, monthly or yearly, " +
        "worked out from the start time in UTC), or none to stop it repeating. Not idempotent when it creates")]
    public async Task<string> SaveEvent(
        [Description("The scheduled event's ID to edit. Leave out to create one")] string? eventId = null,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Name of the event")] string? name = null,
        [Description("ISO 8601 timestamp for when the event starts, e.g. 2027-01-15T18:00:00Z")] string? scheduledStartTime = null,
        [Description("When creating: stage, voice or external")] string? entityType = null,
        [Description("Description of the event")] string? description = null,
        [Description("ISO 8601 timestamp for when the event ends (required for external events)")] string? scheduledEndTime = null,
        [Description("Voice or stage channel ID (required for voice and stage events)")] string? channelId = null,
        [Description("Location or link (required for external events)")] string? location = null,
        [Description("When editing: scheduled, active (start it), completed or canceled")] string? status = null,
        [Description("Make the event repeat: none, daily, weekdays, weekly, every_other_week, monthly or yearly. The day comes from the start time (UTC); none stops it repeating")] string? repeats = null,
        [Description("The event's cover image: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty removes it")] string? image = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
        }

        var repeat = repeats is null ? null : RepeatChoice(repeats);
        var cover = await PictureInput.LoadAsync(image, nameof(image), "event cover images", cancellationToken);

        var start = scheduledStartTime is null ? (DateTimeOffset?)null : ParseTime(scheduledStartTime, nameof(scheduledStartTime));
        var end = scheduledEndTime is null ? (DateTimeOffset?)null : ParseTime(scheduledEndTime, nameof(scheduledEndTime));
        var channel = SnowflakeParser.Optional(channelId, nameof(channelId));
        if (start is { } from && end is { } to && to <= from)
        {
            throw new McpException("scheduledEndTime must be after scheduledStartTime.");
        }

        if (string.IsNullOrWhiteSpace(eventId))
        {
            if (status is not null)
            {
                throw new McpException("status can only be set when editing an event.");
            }

            return await CreateAsync(guild, name, start, end, entityType, description, channel, location, repeat, cover, reason, cancellationToken);
        }

        if (entityType is not null)
        {
            throw new McpException("An event's entityType cannot be changed; delete the event and create a new one.");
        }

        var id = SnowflakeParser.Require(eventId, nameof(eventId));
        var newStatus = status is null ? (GuildScheduledEventStatus?)null : ToolArguments.Choice<GuildScheduledEventStatus?>(
            status, nameof(status),
            ("scheduled", GuildScheduledEventStatus.Scheduled),
            ("active", GuildScheduledEventStatus.Active),
            ("completed", GuildScheduledEventStatus.Completed),
            ("canceled", GuildScheduledEventStatus.Canceled));
        if (newStatus is null && name is null && description is null && start is null && end is null && channel is null && location is null && repeat is null && !cover.Given)
        {
            throw new McpException("Nothing to change: give at least one of status, name, description, scheduledStartTime, scheduledEndTime, channelId, location, repeats or image.");
        }

        if (repeat is not null)
        {
            JsonObject fields = [];
            if (name is not null)
            {
                fields["name"] = name.Trim();
            }

            fields.Set("description", description);

            if (start is { } newStart)
            {
                fields["scheduled_start_time"] = newStart.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
            }

            if (end is { } newEnd)
            {
                fields["scheduled_end_time"] = newEnd.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
            }

            if (channel is { } newChannel)
            {
                fields["channel_id"] = newChannel.ToString(CultureInfo.InvariantCulture);
            }

            if (location is not null)
            {
                fields["entity_metadata"] = new JsonObject { ["location"] = location.Trim() };
            }

            fields.Set("status", (int?)newStatus);

            if (cover.Given)
            {
                fields["image"] = cover.ToJson();
            }

            return await EditRepeatingAsync(guild, id, repeat, fields, start, reason, cancellationToken);
        }

        var updated = await DiscordErrors.RunAsync(async () =>
        {
            if (channel is { } target)
            {
                await RequireVoiceAsync(guild, target, cancellationToken);
            }

            return await rest.ModifyGuildScheduledEventAsync(
                guild,
                id,
                options =>
                {
                    options.Status = newStatus;
                    options.Name = name?.Trim();
                    options.Description = description;
                    options.ScheduledStartTime = start;
                    options.ScheduledEndTime = end;
                    options.ChannelId = channel;
                    options.Metadata = location is null ? null : new GuildScheduledEventMetadataProperties(location.Trim());
                    options.Image = cover.ForNetCord;
                },
                ToolArguments.Reason(reason),
                cancellationToken);
        });

        return $"Updated scheduled event: {updated.Name} (ID: {updated.Id.ToString(CultureInfo.InvariantCulture)}), status {updated.Status}";
    }

    /// <summary>Creates a scheduled event after checking its type: a voice or stage channel event needs a channel, an external event needs a location and an end time.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="name">The event name.</param>
    /// <param name="start">When it starts.</param>
    /// <param name="end">When it ends, or null.</param>
    /// <param name="entityType"><c>voice</c>, <c>stage</c> or <c>external</c>.</param>
    /// <param name="description">The description, or null.</param>
    /// <param name="channel">The voice or stage channel, or null.</param>
    /// <param name="location">Where an external event takes place, or null.</param>
    /// <param name="repeat">The plain repeat word, or null.</param>
    /// <param name="cover">The cover image, if one was given.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> CreateAsync(
        ulong guild, string? name, DateTimeOffset? start, DateTimeOffset? end, string? entityType, string? description, ulong? channel, string? location, string? repeat, Picture cover, string? reason, CancellationToken cancellationToken)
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
            properties.ChannelId = channel ?? throw new McpException("channelId is required for stage and voice events.");
            properties.ScheduledEndTime = end;
        }

        if (repeat is not (null or "none"))
        {
            return await CreateRepeatingAsync(guild, repeat, properties, location, reason, cancellationToken);
        }

        var created = await DiscordErrors.RunAsync(async () =>
        {
            if (properties.ChannelId is { } target && type != GuildScheduledEventEntityType.External)
            {
                await RequireVoiceAsync(guild, target, cancellationToken);
            }

            return await rest.CreateGuildScheduledEventAsync(guild, properties, ToolArguments.Reason(reason), cancellationToken);
        }, nameof(SaveEvent));

        return $"Created scheduled event: {created.Name} (ID: {created.Id.ToString(CultureInfo.InvariantCulture)}) starting {created.ScheduledStartTime:u}";
    }

    /// <summary>Refuses a channel that is not a voice or stage channel of the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task RequireVoiceAsync(ulong guild, ulong channel, CancellationToken cancellationToken)
    {
        var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
        if (found is not VoiceGuildChannel)
        {
            throw new McpException($"Channel {channel} is not a voice or stage channel.");
        }
    }

    /// <summary>
    /// Deletes a scheduled event for good
    /// </summary>
    /// <param name="eventId">The scheduled event's ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_event", Title = "Delete scheduled event", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.CreateEvents, Optional = Permissions.ManageEvents | Permissions.ViewChannel | Permissions.Connect, When = OwnEvents)]
    [Description("Deletes a scheduled event for good")]
    public async Task<string> DeleteEvent(
        [Description("The scheduled event's ID")] string eventId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var id = SnowflakeParser.Require(eventId, nameof(eventId));

        var existing = await DiscordErrors.RunAsync(async () =>
        {
            var found = await rest.GetGuildScheduledEventAsync(guild, id, cancellationToken: cancellationToken);
            await rest.DeleteGuildScheduledEventAsync(guild, id, cancellationToken: cancellationToken);
            return found;
        });

        return $"Deleted scheduled event: {existing.Name} (ID: {eventId.Trim()})";
    }

    /// <summary>
    /// List the active and scheduled events of the server, show one event (eventId), or list the users interested in one (eventId and
    /// users true)
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="eventId">Show only this event</param>
    /// <param name="users">With eventId: list the users interested in the event</param>
    /// <param name="withUserCount">Whether to include the interested-user count (default true)</param>
    /// <param name="limit">With users: max number of users to return (default 100, at most 100)</param>
    /// <param name="exceptionId">With eventId and users: list the users interested in this one changed occurrence of a repeating event</param>
    /// <param name="exceptionIds">With eventId: comma-separated changed-occurrence IDs to also count the interested users of</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_events", Title = "Get scheduled events", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions]
    [Description("List the active and scheduled events of the server, show one event (eventId), or list the users interested in one (eventId and users true)")]
    public async Task<string> GetEvents(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Show only this event")] string? eventId = null,
        [Description("With eventId: list the users interested in the event")] bool users = false,
        [Description("Whether to include the interested-user count (default true)")] bool? withUserCount = null,
        [Description("With users: max number of users to return (default 100, at most 100)")] int? limit = null,
        [Description("With eventId and users: list the users interested in this one changed occurrence of a repeating event")] string? exceptionId = null,
        [Description("With eventId: comma-separated changed-occurrence IDs to also count the interested users of")] string? exceptionIds = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var one = SnowflakeParser.Optional(eventId, nameof(eventId));
        if (users && one is null)
        {
            throw new McpException("users needs an eventId.");
        }

        var occurrence = SnowflakeParser.Optional(exceptionId, nameof(exceptionId));
        var counted = SnowflakeParser.List(exceptionIds, nameof(exceptionIds));
        if ((occurrence is not null && !users) || ((occurrence is not null || counted.Count > 0) && one is null) || (users && counted.Count > 0))
        {
            throw new McpException("exceptionId goes with eventId and users, and exceptionIds goes with eventId alone.");
        }

        if (one is { } id)
        {
            if (!users)
            {
                var found = await DiscordErrors.RunAsync(() => rest.GetGuildScheduledEventAsync(guild, id, withUserCount ?? true, cancellationToken: cancellationToken));
                return counted.Count == 0 ? Line(found)[2..] : Line(found)[2..] + await OccurrenceCountsAsync(guild, id, counted, cancellationToken);
            }

            var count = ToolArguments.OptionalRange(limit, 1, MaxUserList, nameof(limit)) ?? MaxUserList;
            if (occurrence is { } changed)
            {
                return await OccurrenceUsersAsync(guild, id, changed, count, cancellationToken);
            }

            var attendees = await DiscordErrors.RunAsync(async () =>
                await rest.GetGuildScheduledEventUsersAsync(guild, id, new OptionalGuildUsersPaginationProperties { BatchSize = count }).Take(count).ToListAsync(cancellationToken));

            return attendees.Count == 0
                ? "No users are interested in this event."
                : $"Retrieved {attendees.Count.ToString(CultureInfo.InvariantCulture)} interested users:\n"
                  + string.Join('\n', attendees.Select(u => $"- {u.User.Username} (ID: {u.User.Id.ToString(CultureInfo.InvariantCulture)})"));
        }

        var events = await DiscordErrors.RunAsync(() => rest.GetGuildScheduledEventsAsync(guild, withUserCount ?? true, cancellationToken: cancellationToken));

        return events.Count == 0
            ? "No scheduled events found on this server."
            : $"Retrieved {events.Count.ToString(CultureInfo.InvariantCulture)} scheduled events:\n" + string.Join('\n', events.Select(Line));
    }

    /// <summary>Counts the interested users of an event and of some of its changed occurrences.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="eventId">ID of the event.</param>
    /// <param name="exceptions">IDs of the changed occurrences to count.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The lines to add to the event's description.</returns>
    private async Task<string> OccurrenceCountsAsync(ulong guild, ulong eventId, List<ulong> exceptions, CancellationToken cancellationToken)
    {
        var query = "?" + string.Join('&', exceptions.Select(e => "guild_scheduled_event_exception_ids=" + e.ToString(CultureInfo.InvariantCulture)));
        var answer = await DiscordErrors.RunAsync(
            () => RawRest.GetAsync(rest, $"/guilds/{guild}/scheduled-events/{eventId}/users/counts", cancellationToken, query), nameof(GetEvents));
        var counts = answer?["guild_scheduled_event_exception_counts"] as JsonObject;
        return $"\n  • Interested in the whole event: {answer?["guild_scheduled_event_count"]}"
            + string.Concat(exceptions.Select(e => $"\n  • Interested in changed occurrence {e.ToString(CultureInfo.InvariantCulture)}: {counts?[e.ToString(CultureInfo.InvariantCulture)] ?? 0}"));
    }

    /// <summary>Lists the users interested in one changed occurrence of a repeating event.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="eventId">ID of the event.</param>
    /// <param name="exceptionId">ID of the changed occurrence.</param>
    /// <param name="limit">How many users to return, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model.</returns>
    private async Task<string> OccurrenceUsersAsync(ulong guild, ulong eventId, ulong exceptionId, int limit, CancellationToken cancellationToken)
    {
        var answer = await DiscordErrors.RunAsync(
            () => RawRest.GetAsync(rest, $"/guilds/{guild}/scheduled-events/{eventId}/{exceptionId}/users", cancellationToken, $"?limit={limit.ToString(CultureInfo.InvariantCulture)}"),
            nameof(GetEvents));
        var attendees = answer as JsonArray ?? [];
        return attendees.Count == 0
            ? "No users are interested in this occurrence."
            : $"Retrieved {attendees.Count.ToString(CultureInfo.InvariantCulture)} users interested in this occurrence:\n"
              + string.Join('\n', attendees.Select(a => $"- {a?["user"]?["username"]} (ID: {a?["user_id"]})"));
    }

    /// <summary>
    /// Change one occurrence of a repeating event, or cancel it. Leave exceptionId out to create the change (give originalStartTime: when
    /// the occurrence would have started, and any of scheduledStartTime, scheduledEndTime or canceled). Give exceptionId to edit an
    /// existing change; an empty time puts that occurrence back to the event's own time
    /// </summary>
    /// <param name="eventId">The repeating scheduled event's ID</param>
    /// <param name="exceptionId">The changed occurrence's ID to edit. Leave out to create one</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="originalStartTime">When creating: ISO 8601 time the occurrence would have started at</param>
    /// <param name="scheduledStartTime">ISO 8601 time the occurrence starts instead; empty restores the event's own time</param>
    /// <param name="scheduledEndTime">ISO 8601 time the occurrence ends instead; empty restores the event's own time</param>
    /// <param name="canceled">Whether this occurrence is canceled</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_event_exception", Title = "Change one occurrence of a repeating event", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.CreateEvents, Optional = Permissions.ManageEvents | Permissions.ViewChannel | Permissions.Connect, When = OwnEvents)]
    [Description("Change one occurrence of a repeating event, or cancel it. Leave exceptionId out to create the change (give originalStartTime: when the occurrence would have started, " +
        "and any of scheduledStartTime, scheduledEndTime or canceled). Give exceptionId to edit an existing change; an empty time puts that occurrence back to the event's own time")]
    public async Task<string> SaveEventException(
        [Description("The repeating scheduled event's ID")] string eventId,
        [Description("The changed occurrence's ID to edit. Leave out to create one")] string? exceptionId = null,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("When creating: ISO 8601 time the occurrence would have started at")] string? originalStartTime = null,
        [Description("ISO 8601 time the occurrence starts instead; empty restores the event's own time")] string? scheduledStartTime = null,
        [Description("ISO 8601 time the occurrence ends instead; empty restores the event's own time")] string? scheduledEndTime = null,
        [Description("Whether this occurrence is canceled")] bool? canceled = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var id = SnowflakeParser.Require(eventId, nameof(eventId));
        var existing = SnowflakeParser.Optional(exceptionId, nameof(exceptionId));
        var body = new JsonObject();
        if (existing is null)
        {
            if (string.IsNullOrWhiteSpace(originalStartTime))
            {
                throw new McpException("originalStartTime is required to create a change (when the occurrence would have started).");
            }

            body["original_scheduled_start_time"] = ParseTime(originalStartTime, nameof(originalStartTime)).UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
        }
        else if (originalStartTime is not null)
        {
            throw new McpException("originalStartTime only goes with creating a change; Discord does not let it be edited.");
        }

        AddTime(body, "scheduled_start_time", scheduledStartTime, nameof(scheduledStartTime));
        AddTime(body, "scheduled_end_time", scheduledEndTime, nameof(scheduledEndTime));
        body.Set("is_canceled", canceled);

        if (existing is not null && body.Count == 0)
        {
            throw new McpException("Nothing to change: give at least one of scheduledStartTime, scheduledEndTime or canceled.");
        }

        var answer = await DiscordErrors.RunAsync(() => existing is { } edit
            ? RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/scheduled-events/{id}/exceptions/{edit}", body, null, cancellationToken)
            : RawRest.SendAsync(rest, HttpMethod.Post, $"/guilds/{guild}/scheduled-events/{id}/exceptions", body, null, cancellationToken));

        return $"{(existing is null ? "Created" : "Updated")} changed occurrence {answer?["event_exception_id"]} of event {answer?["event_id"]}:"
            + $" starts {answer?["scheduled_start_time"] ?? "as scheduled"}, ends {answer?["scheduled_end_time"] ?? "as scheduled"}, canceled: {answer?["is_canceled"]}";
    }

    /// <summary>Removes the change made to one occurrence, so it follows the repeating event again.</summary>
    /// <param name="eventId">The repeating scheduled event's ID</param>
    /// <param name="exceptionId">The changed occurrence's ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_event_exception", Title = "Undo a change to one occurrence", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.CreateEvents, Optional = Permissions.ManageEvents | Permissions.ViewChannel | Permissions.Connect, When = OwnEvents)]
    [Description("Removes the change made to one occurrence of a repeating event, so that occurrence follows the event's own schedule again")]
    public async Task<string> DeleteEventException(
        [Description("The repeating scheduled event's ID")] string eventId,
        [Description("The changed occurrence's ID")] string exceptionId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var id = SnowflakeParser.Require(eventId, nameof(eventId));
        var exception = SnowflakeParser.Require(exceptionId, nameof(exceptionId));

        await DiscordErrors.RunAsync(() => RawRest.SendEmptyAsync(rest, HttpMethod.Delete, $"/guilds/{guild}/scheduled-events/{id}/exceptions/{exception}", null, cancellationToken));

        return $"Removed the change to occurrence {exception.ToString(CultureInfo.InvariantCulture)} of event {id.ToString(CultureInfo.InvariantCulture)}.";
    }

    /// <summary>Adds a time to a request body: null leaves it out, an empty string sends null, anything else is read as a time.</summary>
    /// <param name="body">The body being built.</param>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The time text given.</param>
    /// <param name="name">The tool parameter name for error messages.</param>
    private static void AddTime(JsonObject body, string key, string? value, string name)
    {
        if (value is not null)
        {
            body[key] = value.Trim().Length == 0 ? null : ParseTime(value, name).UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Reads an ISO 8601 time, taking a time without an offset as UTC.</summary>
    /// <param name="text">The text given.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The time.</returns>
    internal static DateTimeOffset ParseTime(string text, string parameterName)
        => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            ? value
            : throw new McpException($"{parameterName} must be an ISO 8601 timestamp such as 2027-01-15T18:00:00Z, got '{text}'.");

    /// <summary>One list line for an event: name, ID, type, status, start, place and interest.</summary>
    /// <param name="e">The event.</param>
    /// <returns>The line.</returns>
    private static string Line(GuildScheduledEvent e)
        => $"- {e.Name} (ID: {e.Id.ToString(CultureInfo.InvariantCulture)}) | {e.EntityType} | {e.Status} | Starts: {e.ScheduledStartTime:u}"
           + (e.Location is { Length: > 0 } where ? $" | Location: {where}" : string.Empty)
           + (DescribeRepeat(e.RecurrenceRule) is { } repeating ? $" | Repeats: {repeating}" : string.Empty)
           + (e.UserCount is { } interested ? $" | Interested: {interested.ToString(CultureInfo.InvariantCulture)}" : string.Empty);
}
