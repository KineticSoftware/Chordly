namespace Chordly.Tests.Live;

/// <summary>How the parts of a live run share what Discord allows only a few times a minute.</summary>
public class LiveTurnsTests
{
    [Theory]
    [InlineData("search_messages", "searchText", "search")]
    [InlineData("search_messages", "channelId", null)]
    [InlineData("list_threads", "tagIds", "search")]
    [InlineData("list_threads", "status", "channels")]
    [InlineData("list_threads", "channelId", null)]
    [InlineData("get_server", "include", "channels")]
    [InlineData("list_channels", "nameContains", "channels")]
    [InlineData("reorder_channels", "moves", "channels")]
    [InlineData("get_events", "withUserCount", "events")]
    [InlineData("get_events", "eventId", null)]
    [InlineData("get_channel", "channelId", null)]
    public void A_call_counts_against_the_limit_of_what_it_reads(string tool, string argument, string? limit)
        => Assert.Equal(limit, LiveTurns.LimitOf(tool, [("guildId", "1"), (argument, "2")]));

    [Fact]
    public void An_argument_without_a_value_is_as_good_as_none()
        => Assert.Equal("search", LiveTurns.LimitOf("search_messages", [("searchText", "word"), ("channelId", null)]));

    [Fact]
    public async Task Calls_go_in_the_order_they_came_and_one_that_fails_ends_its_turn()
    {
        using LiveTurns turns = new();
        TaskCompletionSource<int> first = new();
        List<int> started = [];

        var failing = turns.TakeAsync("search", () => first.Task);
        var others = Enumerable.Range(2, 5).Select(number => turns.TakeAsync("search", () =>
        {
            started.Add(number);
            return Task.FromResult(number);
        })).ToArray();
        Assert.Empty(started);
        first.SetException(new InvalidOperationException());

        await Assert.ThrowsAsync<InvalidOperationException>(() => failing);
        await Task.WhenAll(others);
        Assert.Equal([2, 3, 4, 5, 6], started);
    }

    [Fact]
    public async Task Calls_with_another_limit_or_none_do_not_wait()
    {
        using LiveTurns turns = new();
        TaskCompletionSource<int> first = new();
        var held = turns.TakeAsync("search", () => first.Task);

        Assert.Equal(2, await turns.TakeAsync("channels", () => Task.FromResult(2)));
        Assert.Equal(3, await turns.TakeAsync(null, () => Task.FromResult(3)));

        first.SetResult(1);
        Assert.Equal(1, await held);
    }
}
