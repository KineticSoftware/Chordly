using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Events;

/// <summary>Who is interested in a changed occurrence of a repeating event. NetCord has no methods for these.</summary>
internal static class EventAttendees
{
    /// <summary>How many are interested in the whole event and in each of the given occurrences.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="scheduled">ID of the event.</param>
    /// <param name="exceptions">IDs of the changed occurrences.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static Task<JsonNode?> CountsAsync(RestClient rest, GuildId guild, ScheduledEventId scheduled, List<ulong> exceptions, CancellationToken cancellationToken)
    {
        var query = StringBuilders.Rent();
        for (var i = 0; i < exceptions.Count; i++)
        {
            query.Append(i == 0 ? '?' : '&').Append("guild_scheduled_event_exception_ids=").Append(exceptions[i]);
        }

        return RawRest.GetAsync(rest, $"/guilds/{guild}/scheduled-events/{scheduled}/users/counts", cancellationToken, StringBuilders.ToStringAndReturn(query));
    }

    /// <summary>The users interested in one changed occurrence.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="scheduled">ID of the event.</param>
    /// <param name="exception">ID of the changed occurrence.</param>
    /// <param name="limit">How many to ask for.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static Task<JsonNode?> OfOccurrenceAsync(RestClient rest, GuildId guild, ScheduledEventId scheduled, EventExceptionId exception, int limit, CancellationToken cancellationToken)
        => RawRest.GetAsync(
            rest, $"/guilds/{guild}/scheduled-events/{scheduled}/{exception}/users", cancellationToken, string.Create(CultureInfo.InvariantCulture, $"?limit={limit}"));
}
