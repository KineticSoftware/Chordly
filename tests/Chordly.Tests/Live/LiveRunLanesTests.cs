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
}
