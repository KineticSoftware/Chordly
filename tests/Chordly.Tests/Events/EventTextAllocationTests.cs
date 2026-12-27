using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Events;

/// <summary>Allocation budget for the event list (R-071).</summary>
public class EventTextAllocationTests
{
    [Fact]
    public async Task A_list_of_events_costs_little_more_than_the_text_and_what_NetCord_builds_on_reading()
    {
        var rule = """{"start":"2027-01-15T18:00:00+00:00","frequency":2,"interval":1,"by_weekday":[4],"by_n_weekday":null,"by_month":null,"by_month_day":null}""";
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => FakeDiscordHandler.EventJson((ulong)i, $"event {i}", recurrenceRule: rule))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{McpTestHelpers.GuildId}/scheduled-events", json);
        var events = await discord.CreateClient().GetGuildScheduledEventsAsync(McpTestHelpers.GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var text = Chordly.Events.EventText.List(events);

        var bytes = AllocationMeter.PerCall(() => Chordly.Events.EventText.List(events), 50);

        // Besides the final string: 32 B an event for the start time, until the JIT has fully optimised its formatting.
        Assert.True(bytes <= (text.Length * 2) + 5_000, $"EventText.List(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }
}
