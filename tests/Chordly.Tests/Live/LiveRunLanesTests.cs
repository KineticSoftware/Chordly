using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>The parts of a live run that go on at the same time.</summary>
public class LiveRunLanesTests
{
    [Fact]
    public async Task Parts_run_at_the_same_time_and_their_lines_stay_together()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);
        TaskCompletionSource secondStarted = new();

        await run.SideBySideAsync(("First", FirstAsync), ("Second", SecondAsync));

        Assert.Equal(["one", "two", "three"], run.Steps.Select(step => step.Note));

        async Task FirstAsync(LiveRun lane)
        {
            lane.Skip("a", "one");
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken); // it would never start if they took turns
            lane.Skip("a", "two");
        }

        Task SecondAsync(LiveRun lane)
        {
            lane.Skip("b", "three");
            secondStarted.SetResult();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_part_that_breaks_is_one_failed_line_without_the_message_and_the_others_go_on()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);

        await run.SideBySideAsync(("Broken", BrokenAsync), ("Whole", WholeAsync));

        Assert.Equal([Outcome.Skipped, Outcome.Failed, Outcome.Skipped], run.Steps.Select(step => step.Outcome));
        Assert.Equal("Broken", run.Steps[1].Tool);
        Assert.Contains(nameof(InvalidOperationException), run.Steps[1].Note, StringComparison.Ordinal);
        Assert.DoesNotContain("somebody", run.Report(), StringComparison.Ordinal);

        static Task BrokenAsync(LiveRun lane)
        {
            lane.Skip("a", "before");
            throw new InvalidOperationException("somebody's name");
        }

        static async Task WholeAsync(LiveRun lane)
        {
            await Task.Yield();
            lane.Skip("b", "after");
        }
    }

    [Fact]
    public async Task Parts_within_a_part_go_in_the_same_report_with_what_they_used()
    {
        await using var server = await TestMcpServer.StartAsync(new LiveServerFake().Discord, GuildId.ToString());
        var run = LiveRun.Rehearse(server.Client, server.Client, GuildId.ToString());

        await run.SideBySideAsync(("Outer", lane => lane.SideBySideAsync(
            ("Inner one", inner => inner.CallAsync("list_roles", "one")),
            ("Inner two", inner => inner.CallAsync("list_roles", "two")))));

        Assert.Equal(["one", "two"], run.Steps.Select(step => step.Step));
        Assert.True(run.Coverage.IsUsed("list_roles"));
        var times = run.Times.Report();
        Assert.All(["| Outer |", "| Inner one |", "| Inner two |", "| list_roles: two |"], row => Assert.Contains(row, times, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Parts_and_parts_within_them_leave_out_the_edits_of_roles_too()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);
        run.LeaveOutRoleEdits("none left");

        await run.SideBySideAsync(("Outer", OuterAsync));

        Assert.Equal(["outer: none left", "inner: none left"], run.Steps.Select(step => step.Note));

        static Task OuterAsync(LiveRun lane)
        {
            Assert.True(lane.SkipsRoleEdit("save_role", "outer"));
            return lane.SideBySideAsync(("Inner", InnerAsync));
        }

        static Task InnerAsync(LiveRun lane)
        {
            Assert.True(lane.SkipsRoleEdit("save_role", "inner"));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Parts_take_turns_at_the_gateway_and_at_searches_of_the_server()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);
        List<LiveRun> all = [run, run.Through(server.Client)];

        await run.SideBySideAsync(("Outer", OuterAsync));

        Assert.Equal(4, all.Count);
        Assert.Single(all.Select(each => each.Gateway).Distinct());
        Assert.Single(all.Select(each => each.Turns).Distinct());

        Task OuterAsync(LiveRun lane)
        {
            all.Add(lane);
            return lane.SideBySideAsync(("Inner", InnerAsync));
        }

        Task InnerAsync(LiveRun lane)
        {
            all.Add(lane);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_search_of_the_whole_server_waits_for_its_turn_and_one_of_a_channel_does_not()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        var run = LiveRun.Rehearse(server.Client, server.Client, GuildId.ToString());
        TaskCompletionSource<bool> turn = new();
        var held = run.Turns.TakeAsync("search", () => turn.Task);

        var waiting = run.QuietAsync("search_messages", ("searchText", "word"));
        await run.QuietAsync("search_messages", ("searchText", "word"), ("channelId", ChannelId.ToString()));

        Assert.False(waiting.IsCompleted);
        Assert.DoesNotContain(discord.Requests, IsSearch);
        turn.SetResult(true);
        await held;
        await waiting;
        Assert.Contains(discord.Requests, IsSearch);

        static bool IsSearch(FakeDiscordHandler.Recorded request) => request.PathAndQuery.Contains("/messages/search", StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_that_is_cancelled_ends_with_the_lines_it_has()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);

        await Assert.ThrowsAsync<OperationCanceledException>(() => run.SideBySideAsync(new CancellationToken(canceled: true), ("Stopped", StoppedAsync)));

        Assert.Equal("before", Assert.Single(run.Steps).Note);

        static Task StoppedAsync(LiveRun lane)
        {
            lane.Skip("a", "before");
            throw new OperationCanceledException();
        }
    }

    /// <summary>What runs beside the run, or through another process, acts as the same test bot.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Parts_and_other_processes_keep_the_test_bot()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        LiveTestBot bot = new(3, "made-up");
        var run = LiveRun.Rehearse(server.Client, server.Client, "1", bot);
        LiveTestBot? inner = null;

        await run.SideBySideAsync(("Outer", lane => lane.SideBySideAsync(("Inner", InnerAsync))));

        Assert.Same(bot, inner);
        Assert.Same(bot, run.Through(server.Client).Bot);

        Task InnerAsync(LiveRun lane)
        {
            inner = lane.Bot;
            return Task.CompletedTask;
        }
    }
}
