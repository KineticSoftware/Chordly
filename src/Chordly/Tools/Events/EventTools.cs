using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Access;
using Chordly.Common;
using Chordly.Events;
using Chordly.Images;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Events;

[McpServerToolType]
[ToolGroup("Events")]
public sealed class EventTools(RestClient rest, GuildResolver guilds)
{
    private const string ChannelNote = "View Channels and Connect are needed when the event is in a voice or stage channel";
    private const string OwnEvents = "Create Events covers events the bot created itself; View Channels and Connect are needed when the event is in a voice or stage channel";
    private const int MaxUserList = 100;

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

        var repeat = repeats is null ? null : RepeatRules.Choice(repeats);
        var cover = await PictureInput.LoadAsync(image, nameof(image), "event cover images", cancellationToken);

        var start = scheduledStartTime is null ? (DateTimeOffset?)null : IsoTime.Parse(scheduledStartTime, nameof(scheduledStartTime));
        var end = scheduledEndTime is null ? (DateTimeOffset?)null : IsoTime.Parse(scheduledEndTime, nameof(scheduledEndTime));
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

            return await CreateAsync(guild, EventCreation.Read(name, start, end, entityType, description, channel, location, cover), location, repeat, reason, cancellationToken);
        }

        if (entityType is not null)
        {
            throw new McpException("An event's entityType cannot be changed; delete the event and create a new one.");
        }

        var id = SnowflakeParser.Require(eventId, nameof(eventId));
        var edit = new EventEdit
        {
            Status = EventEdit.ReadStatus(status),
            Name = name,
            Description = description,
            Start = start,
            End = end,
            Channel = channel,
            Location = location,
            Cover = cover,
        };
        if (edit.ChangesNothing && repeat is null)
        {
            throw new McpException("Nothing to change: give at least one of status, name, description, scheduledStartTime, scheduledEndTime, channelId, location, repeats or image.");
        }

        if (repeat is not null)
        {
            var fields = edit.ToFields();
            var answer = await DiscordErrors.RunAsync(() => edit.SendRepeatingAsync(rest, guild, id, repeat, fields, reason, cancellationToken));
            return EventText.UpdatedRepeating(answer, repeat);
        }

        var updated = await DiscordErrors.RunAsync(() => edit.SendAsync(rest, guild, id, reason, cancellationToken));

        return EventText.Updated(updated);
    }

    /// <summary>Creates an event from checked arguments and says what was created.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="properties">The event.</param>
    /// <param name="location">Where an external event is, or null.</param>
    /// <param name="repeat">The repeat word, or null.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> CreateAsync(
        ulong guild, GuildScheduledEventProperties properties, string? location, string? repeat, string? reason, CancellationToken cancellationToken)
    {
        if (repeat is not (null or "none"))
        {
            var body = EventCreation.RepeatingBody(properties, location, repeat);
            var answer = await DiscordErrors.RunAsync(() => EventCreation.CreateRepeatingAsync(rest, guild, properties, body, reason, cancellationToken), nameof(SaveEvent));
            return EventText.CreatedRepeating(answer, repeat);
        }

        var created = await DiscordErrors.RunAsync(() => EventCreation.CreateAsync(rest, guild, properties, reason, cancellationToken), nameof(SaveEvent));

        return EventText.Created(created);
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
                if (counted.Count == 0)
                {
                    return EventText.One(found);
                }

                var line = EventText.One(found);
                return line + await OccurrenceCountsAsync(guild, id, counted, cancellationToken);
            }

            var count = ToolArguments.OptionalRange(limit, 1, MaxUserList, nameof(limit)) ?? MaxUserList;
            if (occurrence is { } changed)
            {
                return await OccurrenceUsersAsync(guild, id, changed, count, cancellationToken);
            }

            return EventText.Interested(await DiscordErrors.RunAsync(async () =>
                await rest.GetGuildScheduledEventUsersAsync(guild, id, new OptionalGuildUsersPaginationProperties { BatchSize = count }).Take(count).ToListAsync(cancellationToken)));
        }

        return EventText.List(await DiscordErrors.RunAsync(() => rest.GetGuildScheduledEventsAsync(guild, withUserCount ?? true, cancellationToken: cancellationToken)));
    }

    /// <summary>
    /// Reads how many are interested in the whole series and in each of the given changed occurrences (user counts), as extra lines for the event.
    /// </summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="eventId">ID of the event.</param>
    /// <param name="exceptions">IDs of the changed occurrences.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The lines, starting with a line break.</returns>
    private async Task<string> OccurrenceCountsAsync(ulong guild, ulong eventId, List<ulong> exceptions, CancellationToken cancellationToken)
    {
        var answer = await DiscordErrors.RunAsync(() => EventAttendees.CountsAsync(rest, guild, eventId, exceptions, cancellationToken), nameof(GetEvents));
        return EventText.Counts(answer, exceptions);
    }

    /// <summary>Lists who is interested in one changed occurrence of a repeating event.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="eventId">ID of the event.</param>
    /// <param name="exceptionId">ID of the changed occurrence.</param>
    /// <param name="limit">How many to ask for.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The list text.</returns>
    private async Task<string> OccurrenceUsersAsync(ulong guild, ulong eventId, ulong exceptionId, int limit, CancellationToken cancellationToken)
    {
        var answer = await DiscordErrors.RunAsync(() => EventAttendees.OfOccurrenceAsync(rest, guild, eventId, exceptionId, limit, cancellationToken), nameof(GetEvents));
        return EventText.InterestedInOccurrence(answer as JsonArray ?? []);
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
        var body = EventExceptions.Read(existing is null, originalStartTime, scheduledStartTime, scheduledEndTime, canceled);

        var answer = await DiscordErrors.RunAsync(() => EventExceptions.SendAsync(rest, guild, id, existing, body, cancellationToken));

        return EventText.Occurrence(existing is null, answer);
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

        await DiscordErrors.RunAsync(() => EventExceptions.DeleteAsync(rest, guild, id, exception, cancellationToken));

        return $"Removed the change to occurrence {exception.ToString(CultureInfo.InvariantCulture)} of event {id.ToString(CultureInfo.InvariantCulture)}.";
    }
}
