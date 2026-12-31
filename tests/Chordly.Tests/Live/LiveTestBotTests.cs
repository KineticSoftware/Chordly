namespace Chordly.Tests.Live;

/// <summary>What a server process gets of a test bot, and what a log can get of it.</summary>
public class LiveTestBotTests
{
    /// <summary>The first bot has the variable the server reads, so that one bot works as it did before there were more.</summary>
    /// <param name="number">The bot's number.</param>
    /// <param name="variable">The variable of its token.</param>
    [Theory]
    [InlineData(1, "CHORDLY_DISCORD_TOKEN")]
    [InlineData(2, "CHORDLY_LIVE_BOT_TOKEN_2")]
    [InlineData(4, "CHORDLY_LIVE_BOT_TOKEN_4")]
    public void Each_bot_has_a_variable(int number, string variable) => Assert.Equal(variable, LiveTestBot.Variable(number));

    /// <summary>Its text is its number, so that a bot printed by mistake shows no token.</summary>
    [Fact]
    public void Its_text_holds_no_token() => Assert.Equal("test bot 3", new LiveTestBot(3, "made-up", "bot.token").ToString());

    /// <summary>A process gets the chosen bot's token or token file, and never both or another bot's.</summary>
    /// <param name="file">The token file, or null.</param>
    /// <param name="token">The token the process is given.</param>
    [Theory]
    [InlineData("bot.token", null)]
    [InlineData(null, "made-up")]
    public void A_process_runs_as_the_chosen_bot(string? file, string? token)
    {
        var environment = LiveRun.EnvironmentFor("1", "data", preview: false, new LiveTestBot(3, "made-up", file));

        Assert.Equal((token, file), (environment["CHORDLY_DISCORD_TOKEN"], environment["CHORDLY_DISCORD_TOKEN_FILE"]));
        Assert.Null(environment["Discord__Token"]);
    }

    /// <summary>The tokens of the other bots are taken away from a process.</summary>
    [Fact]
    public void A_process_gets_no_other_bots_token()
    {
        var environment = LiveRun.EnvironmentFor("1", "data", preview: false, new LiveTestBot(3, "made-up"));

        Assert.All(Enumerable.Range(2, LiveBotPool.Size - 1), number =>
        {
            Assert.True(environment.TryGetValue(LiveTestBot.Variable(number), out var token) && token is null);
            Assert.True(environment.TryGetValue(LiveTestBot.Variable(number) + "_FILE", out var file) && file is null);
        });
    }

    /// <summary>A process that runs as a test bot has no use for the member bot's token.</summary>
    [Fact]
    public void A_process_does_not_get_the_member_bots_token()
    {
        var environment = LiveRun.EnvironmentFor("1", "data", preview: false, new LiveTestBot(1, "made-up"));

        Assert.True(environment.TryGetValue(LiveAccounts.MemberVariable, out var token) && token is null);
    }

    /// <summary>A program that needs no token has every one of them taken away.</summary>
    [Fact]
    public void A_program_that_needs_no_token_gets_none()
    {
        var environment = LiveTestBot.NoTokens();

        Assert.All(environment.Values, Assert.Null);
        Assert.Contains("Discord__Token", environment);
        Assert.Contains(LiveAccounts.MemberVariable, environment);
        Assert.All(Enumerable.Range(1, LiveBotPool.Size), number =>
        {
            Assert.Contains(LiveTestBot.Variable(number), environment);
            Assert.Contains(LiveTestBot.Variable(number) + "_FILE", environment);
        });
    }
}
