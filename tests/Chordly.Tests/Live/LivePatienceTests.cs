namespace Chordly.Tests.Live;

/// <summary>How the live run waits for what Discord shows only after a moment.</summary>
public class LivePatienceTests
{
    [Theory]
    [InlineData(1, new[] { 0.25, 0.5, 1, 2, 0.25 })]
    [InlineData(3, new[] { 0.25, 0.5, 1, 2, 4, 4, 0.25 })]
    public void It_starts_short_and_lasts_as_long_as_the_usual_waits(int waits, double[] seconds)
    {
        var all = Waits(new LivePatience(waits, TimeSpan.FromSeconds(4)));

        Assert.Equal(seconds, all.Select(wait => wait.TotalSeconds));
        Assert.Equal(waits * 4, all.Sum(wait => wait.TotalSeconds));
    }

    [Fact]
    public void With_a_length_for_every_wait_none_is_shorter_but_the_last()
        => Assert.Equal([6, 6, 3], Waits(new LivePatience(5, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6))).Select(wait => wait.TotalSeconds));

    [Theory]
    [InlineData("searchText", new double[] { 6, 6 })]
    [InlineData("channelId", new[] { 0.1875, 0.375, 0.75, 1.5, 3, 3, 3, 0.1875 })]
    public void Between_searches_of_the_server_every_wait_is_long(string argument, double[] seconds)
        => Assert.Equal(seconds, Waits(LiveRun.PatienceFor("search_messages", tries: 5, [(argument, "1")], TimeSpan.FromSeconds(3))).Select(wait => wait.TotalSeconds));

    [Fact]
    public void With_no_waits_nothing_is_tried_again() => Assert.Empty(Waits(new LivePatience(0, TimeSpan.FromSeconds(4))));

    [Fact]
    public void A_rehearsal_tries_again_as_often_without_waiting()
        => Assert.Equal([TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero], Waits(new LivePatience(3, TimeSpan.Zero)));

    [Fact]
    public async Task Waiting_says_whether_there_is_a_next_try()
    {
        LivePatience patience = new(1, TimeSpan.Zero);

        Assert.True(await patience.WaitAsync());
        Assert.False(await patience.WaitAsync());
    }

    private static List<TimeSpan> Waits(LivePatience patience)
    {
        List<TimeSpan> waits = [];
        while (patience.Next() is { } wait)
        {
            waits.Add(wait);
        }

        return waits;
    }
}
