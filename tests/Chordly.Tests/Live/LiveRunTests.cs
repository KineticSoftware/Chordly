namespace Chordly.Tests.Live;

/// <summary>Which lines of the live run's report fail it.</summary>
public class LiveRunTests
{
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