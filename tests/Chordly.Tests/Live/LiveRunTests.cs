using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>Which lines of the live run's report fail it.</summary>
public class LiveRunTests
{
    [Fact]
    public async Task The_report_has_what_fails_the_run_on_top_and_keeps_the_order_of_the_run_within_an_outcome()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForSteps(server.Client, "1");
        (string Tool, string Step, Outcome Outcome)[] steps =
        [
            ("get_server", "first", Outcome.Passed), ("ban_member", "meant to", Outcome.Expected), ("get_server", "vanity_url", Outcome.NoPermission), ("ban_member", "held back", Outcome.Previewed),
            ("pin_message", "no right", Outcome.NoPermission), ("edit_server", "left out", Outcome.Skipped), ("save_role", "refused", Outcome.Refused), ("send_message", "one", Outcome.Failed),
            ("get_server", "last", Outcome.Passed), ("add_reaction", "two", Outcome.Failed),
        ];
        run.Steps.AddRange(steps.Select(step => new LiveStep(step.Tool, step.Step, step.Outcome, string.Empty)));

        var rows = run.Report().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(2).Select(row => row.Split(" | ")[1]);

        Assert.Equal(["one", "two", "refused", "no right", "vanity_url", "left out", "held back", "meant to", "first", "last"], rows);
    }

    [Theory]
    [InlineData("Failed", "send_message", "text", true)]
    [InlineData("Refused", "send_message", "text", true)]
    [InlineData("NoPermission", "send_message", "text", true)]
    [InlineData("NoPermission", "get_server", "vanity_url", false)]
    [InlineData("Failed", "get_server", "vanity_url", true)]
    [InlineData("Passed", "send_message", "text", false)]
    [InlineData("Expected", "get_members", "a page, intent off", false)]
    [InlineData("Previewed", "ban_member", "an ID that is nobody", false)]
    [InlineData("Skipped", "leave_server", "not run", false)]
    public void Only_a_refusal_that_is_named_is_let_through(string outcome, string tool, string step, bool fails)
        => Assert.Equal(fails, LiveRun.Fails(new LiveStep(tool, step, Enum.Parse<Outcome>(outcome), string.Empty)));
}