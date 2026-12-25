using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Events;

/// <summary>The changes one <c>save_event</c> call asks of an existing event.</summary>
internal sealed record EventEdit
{
    /// <summary>The new status, or null.</summary>
    public GuildScheduledEventStatus? Status { get; init; }

    /// <summary>The new name, or null.</summary>
    public string? Name { get; init; }

    /// <summary>The new description, or null.</summary>
    public string? Description { get; init; }

    /// <summary>The new start, or null.</summary>
    public DateTimeOffset? Start { get; init; }

    /// <summary>The new end, or null.</summary>
    public DateTimeOffset? End { get; init; }

    /// <summary>The new voice or stage channel, or null.</summary>
    public ChannelId? Channel { get; init; }

    /// <summary>The new location, or null.</summary>
    public string? Location { get; init; }

    /// <summary>The new cover picture.</summary>
    public Picture Cover { get; init; }

    /// <summary>Whether nothing was given to change, apart from how the event repeats.</summary>
    public bool ChangesNothing
        => Status is null && Name is null && Description is null && Start is null && End is null && Channel is null && Location is null && !Cover.Given;

    /// <summary>Reads the <c>status</c> argument.</summary>
    /// <param name="status">The word given, or null.</param>
    /// <returns>The status, or null.</returns>
    public static GuildScheduledEventStatus? ReadStatus(string? status)
        => status is null ? null : ToolArguments.Choice<GuildScheduledEventStatus?>(
            status, nameof(status),
            ("scheduled", GuildScheduledEventStatus.Scheduled),
            ("active", GuildScheduledEventStatus.Active),
            ("completed", GuildScheduledEventStatus.Completed),
            ("canceled", GuildScheduledEventStatus.Canceled));

    /// <summary>Changes an event that is edited as a whole, after checking a new channel.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="id">ID of the event.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The event as it is now.</returns>
    public async Task<GuildScheduledEvent> SendAsync(RestClient rest, GuildId guild, ScheduledEventId id, string? reason, CancellationToken cancellationToken)
    {
        if (Channel is { } target)
        {
            await EventVoice.RequireAsync(rest, guild, target, cancellationToken);
        }

        return await rest.ModifyGuildScheduledEventAsync(guild.Value, id.Value, Fill, ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>The fields of a request that also changes how the event repeats, which NetCord cannot send.</summary>
    /// <returns>The body, without the rule.</returns>
    public JsonObject ToFields()
    {
        JsonObject fields = [];
        if (Name is not null)
        {
            fields["name"] = Name.Trim();
        }

        fields.Set("description", Description);

        if (Start is { } start)
        {
            fields["scheduled_start_time"] = EventTimes.Write(start);
        }

        if (End is { } end)
        {
            fields["scheduled_end_time"] = EventTimes.Write(end);
        }

        if (Channel is { } channel)
        {
            fields["channel_id"] = channel.ToString(CultureInfo.InvariantCulture);
        }

        if (Location is not null)
        {
            fields["entity_metadata"] = new JsonObject { ["location"] = Location.Trim() };
        }

        fields.Set("status", (int?)Status);

        if (Cover.Given)
        {
            fields["image"] = Cover.ToJson();
        }

        return fields;
    }

    /// <summary>
    /// Changes an event together with how it repeats. A rule is worked out from the new start time, or from the event's own.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="id">ID of the event.</param>
    /// <param name="word">The repeat word; "none" stops the repeating.</param>
    /// <param name="fields">The body from <see cref="ToFields"/>; the rule is added to it.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public async Task<JsonNode?> SendRepeatingAsync(
        RestClient rest, GuildId guild, ScheduledEventId id, string word, JsonObject fields, string? reason, CancellationToken cancellationToken)
    {
        if (word == "none")
        {
            fields["recurrence_rule"] = null;
        }
        else
        {
            var first = Start ?? (await rest.GetGuildScheduledEventAsync(guild.Value, id.Value, cancellationToken: cancellationToken)).ScheduledStartTime;
            fields["recurrence_rule"] = RepeatRules.Rule(word, first);
        }

        return await RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/scheduled-events/{id}", fields, ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>Puts the changes into the options of an edit; what is null is left as it is.</summary>
    /// <param name="options">The options of the edit.</param>
    private void Fill(GuildScheduledEventOptions options)
    {
        options.Status = Status;
        options.Name = Name?.Trim();
        options.Description = Description;
        options.ScheduledStartTime = Start;
        options.ScheduledEndTime = End;
        options.ChannelId = Channel?.Value;
        options.Metadata = Location is null ? null : new GuildScheduledEventMetadataProperties(Location.Trim());
        options.Image = Cover.ForNetCord;
    }
}
