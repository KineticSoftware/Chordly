namespace Chordly.Tests.Live;

/// <summary>Which token the live run uses for what it does without a tool.</summary>
public class LiveBotTests
{
    [Theory]
    [InlineData("test-bot.token", "from the file")]
    [InlineData(null, "from the environment")]
    public void A_token_file_wins_over_a_token_in_the_environment(string? tokenFile, string expected)
    {
        var environment = new Dictionary<string, string?>
        {
            ["CHORDLY_DISCORD_TOKEN"] = "from the environment",
            ["CHORDLY_DISCORD_TOKEN_FILE"] = tokenFile,
        };

        Assert.Equal(expected, LiveBot.Token(environment.GetValueOrDefault, _ => "from the file"));
    }
}
