using Chordly.Events;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Events;

/// <summary>Who is interested in changed occurrences.</summary>
public class EventAttendeesTests
{
    [Fact]
    public async Task Each_occurrence_is_named_in_the_query()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/5/users/counts", "{}")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/5/7/users", "[]");
        var rest = discord.CreateClient();
        var token = TestContext.Current.CancellationToken;

        await EventAttendees.CountsAsync(rest, new(GuildId), new(5), [7, 8], token);
        await EventAttendees.OfOccurrenceAsync(rest, new(GuildId), new(5), new(7), 3, token);

        Assert.EndsWith("/users/counts?guild_scheduled_event_exception_ids=7&guild_scheduled_event_exception_ids=8", discord.Requests[0].PathAndQuery, StringComparison.Ordinal);
        Assert.EndsWith("/users?limit=3", discord.Requests[1].PathAndQuery, StringComparison.Ordinal);
    }
}
