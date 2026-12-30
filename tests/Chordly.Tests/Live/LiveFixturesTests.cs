namespace Chordly.Tests.Live;

/// <summary>How the live run finds what a person left for it, and that it does not say who.</summary>
public class LiveFixturesTests
{
    private static readonly (ulong, ulong, bool, string, string?) s_written = (5, 7, false, LiveFixtures.MessageText + " <@1>", null);
    private static readonly (ulong, ulong, bool, string, string?) s_poll = (4, 8, true, string.Empty, LiveFixtures.PollText + ": which?");

    [Fact]
    public void The_persons_message_and_the_poll_are_found()
        => Assert.Equal(new LiveFixtures("3", "5", "4", "7"), LiveFixtures.Pick("3", [(6, 9, false, "something else", null), s_written, s_poll]));

    [Fact]
    public void Nothing_is_found_when_one_of_them_is_missing_or_a_bot_wrote_the_message()
    {
        Assert.Null(LiveFixtures.Pick("3", [s_written]));
        Assert.Null(LiveFixtures.Pick("3", [s_poll]));
        Assert.Null(LiveFixtures.Pick("3", [s_poll, (5, 7, true, LiveFixtures.MessageText, null)]));
    }

    [Fact]
    public void The_report_does_not_say_who_the_person_is()
    {
        var fixtures = new LiveFixtures("3", "5", "4", "100000000000000007");

        Assert.Equal("(ID: (the person's ID))", fixtures.Missing("nobody", ["(ID: 100000000000000007)"]));
        Assert.Null(fixtures.Missing("- somebody (ID: 100000000000000007)", ["(ID: 100000000000000007)"]));
    }
}
