using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>How the live run counts its time.</summary>
public class LiveTimesTests
{
    private readonly ManualTimeProvider _clock = new();

    [Fact]
    public void A_section_shows_what_its_time_was_spent_on()
    {
        LiveTimes times = new(_clock);
        times.Section("First");
        Pause(times, 1);
        Call(times, 2);
        _clock.Advance(TimeSpan.FromSeconds(4));
        times.Section("Second");
        Call(times, 8);

        var rows = Rows(times.Report());

        Assert.Equal(["| First | 7.0 | 1 | 2.0 | 1.0 | 4.0 |", "| Second | 8.0 | 1 | 8.0 | 0.0 | 0.0 |", "| **The whole run** | 15.0 | 2 | 10.0 | 1.0 | 4.0 |"], rows);
    }

    [Fact]
    public void The_slowest_step_comes_first_with_all_the_time_since_the_step_before()
    {
        LiveTimes times = new(_clock);
        times.Section("All");
        Call(times, 1);
        times.Step("get_server", "quick");
        Call(times, 1); // a call that keeps no line, such as one that was tried again
        _clock.Advance(TimeSpan.FromSeconds(3));
        Call(times, 1);
        times.Step("list_threads", "late");

        var rows = Rows(times.Report());

        Assert.Equal(["| list_threads: late | 5.0 | 2 | 2.0 | 0.0 | 3.0 |", "| get_server: quick | 1.0 | 1 | 1.0 | 0.0 | 0.0 |"], rows[2..]);
    }

    [Fact]
    public void Only_the_slowest_steps_are_listed()
    {
        LiveTimes times = new(_clock);
        for (var i = 0; i < 40; i++)
        {
            Call(times, i);
            times.Step("get_server", $"step {i}");
        }

        var rows = Rows(times.Report());

        Assert.Equal(26, rows.Length); // the whole run, and 25 steps
        Assert.StartsWith("| get_server: step 39 |", rows[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_counts_its_calls_and_gives_each_line_its_time()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);

        await run.TryAsync("get_bot_identity", "one call");
        run.Times.Section("Empty");

        var rows = Rows(run.Times.Report());
        Assert.Equal(["Empty", "**The whole run**", "get_bot_identity: one call"], rows.Select(row => row.Split('|')[1].Trim()));
        Assert.Equal(["0", "1", "1"], rows.Select(row => row.Split('|')[3].Trim()));
    }

    private static string[] Rows(string report)
        => [.. report.Split('\n').Where(line => line.StartsWith("| ", StringComparison.Ordinal) && !line.Contains("| Seconds |", StringComparison.Ordinal))];

    private void Pause(LiveTimes times, int seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        times.Paused(TimeSpan.FromSeconds(seconds));
    }

    private void Call(LiveTimes times, int seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        times.Called(TimeSpan.FromSeconds(seconds));
    }
}
