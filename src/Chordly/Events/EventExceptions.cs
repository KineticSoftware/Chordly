using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Events;

/// <summary>Changes to single occurrences of a repeating event ("exceptions"). NetCord has no methods for them.</summary>
internal static class EventExceptions
{
    /// <summary>Checks the arguments of a change to one occurrence.</summary>
    /// <param name="creating">Whether the change is new.</param>
    /// <param name="originalStartTime">When the occurrence would have started; only for a new change.</param>
    /// <param name="scheduledStartTime">The new start, empty for the event's own, or null.</param>
    /// <param name="scheduledEndTime">The new end, empty for the event's own, or null.</param>
    /// <param name="canceled">Whether the occurrence is called off, or null.</param>
    /// <returns>The request body.</returns>
    public static JsonObject Read(bool creating, string? originalStartTime, string? scheduledStartTime, string? scheduledEndTime, bool? canceled)
    {
        var body = new JsonObject();
        if (creating)
        {
            if (string.IsNullOrWhiteSpace(originalStartTime))
            {
                throw new McpException("originalStartTime is required to create a change (when the occurrence would have started).");
            }

            body["original_scheduled_start_time"] = EventTimes.Write(IsoTime.Parse(originalStartTime, nameof(originalStartTime)));
        }
        else if (originalStartTime is not null)
        {
            throw new McpException("originalStartTime only goes with creating a change; Discord does not let it be edited.");
        }

        EventTimes.Add(body, "scheduled_start_time", scheduledStartTime, nameof(scheduledStartTime));
        EventTimes.Add(body, "scheduled_end_time", scheduledEndTime, nameof(scheduledEndTime));
        body.Set("is_canceled", canceled);

        return !creating && body.Count == 0
            ? throw new McpException("Nothing to change: give at least one of scheduledStartTime, scheduledEndTime or canceled.")
            : body;
    }

    /// <summary>Creates a change, or edits an existing one.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="scheduled">ID of the event.</param>
    /// <param name="exception">ID of the change to edit, or null to create one.</param>
    /// <param name="body">The body from <see cref="Read"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static Task<JsonNode?> SendAsync(RestClient rest, GuildId guild, ScheduledEventId scheduled, EventExceptionId? exception, JsonObject body, CancellationToken cancellationToken)
        => exception is { } edit
            ? RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/scheduled-events/{scheduled}/exceptions/{edit}", body, null, cancellationToken)
            : RawRest.SendAsync(rest, HttpMethod.Post, $"/guilds/{guild}/scheduled-events/{scheduled}/exceptions", body, null, cancellationToken);

    /// <summary>Removes a change, so the occurrence is as the event says again.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="scheduled">ID of the event.</param>
    /// <param name="exception">ID of the change.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that ends when Discord has answered.</returns>
    public static Task DeleteAsync(RestClient rest, GuildId guild, ScheduledEventId scheduled, EventExceptionId exception, CancellationToken cancellationToken)
        => RawRest.SendEmptyAsync(rest, HttpMethod.Delete, $"/guilds/{guild}/scheduled-events/{scheduled}/exceptions/{exception}", null, cancellationToken);
}
