using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>What is said of the bots that were asked.</summary>
public class LiveBotChoiceTests
{
    /// <summary>A bot, of which only the number is known here.</summary>
    /// <param name="number">Its number.</param>
    /// <param name="made">How many roles it can make.</param>
    /// <param name="edits">How many edits it can make.</param>
    /// <param name="problem">What went wrong, if anything did.</param>
    /// <returns>What is known of it.</returns>
    private static LiveBotAnswer Answer(int number, int? made, int? edits, string? problem = null) => new(new LiveTestBot(number, "made-up"), new(made, edits), problem);

    /// <summary>Enough of both is best, then no edits, then no answer, then no roles.</summary>
    [Fact]
    public void The_answers_are_told_apart()
    {
        Assert.Equal(0, Answer(1, 240, 900).Rank);
        Assert.Equal(1, Answer(1, 240, 3).Rank);
        Assert.Equal(2, Answer(1, null, null, "no answer").Rank);
        Assert.Equal(3, Answer(1, 3, 900).Rank);
        Assert.Null(new LiveBotAnswer(new LiveTestBot(1, "made-up"), null, "no answer").Rank);
    }

    /// <summary>The report has a line for each bot that was passed over, and the run goes on.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_bot_that_was_passed_over_is_a_skipped_line()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);

        LiveSmokeTests.RequireRoles(run, new LiveBotChoice(Answer(4, 240, 900), [Answer(3, 2, 900)], 4));

        var line = Assert.Single(run.Steps);
        Assert.Equal(("test bot 3", Outcome.Skipped), (line.Tool, line.Outcome));
        Assert.Contains("make 2 more roles", line.Note, StringComparison.Ordinal);
    }

    /// <summary>No token is in any text of a choice, printed whole or not.</summary>
    [Fact]
    public void No_text_holds_a_token()
    {
        LiveBotChoice choice = new(Answer(4, 1, 1), [Answer(3, 2, 900)], 4);

        Assert.All([choice.ToString(), choice.Report(), choice.NoRun!, choice.Answer.ToString()], text => Assert.DoesNotContain("made-up", text, StringComparison.Ordinal));
    }
}
