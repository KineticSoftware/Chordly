namespace Chordly.Tests.Live;

/// <summary>What Docker is told, which needs no Docker to check.</summary>
public class LiveContainerTests
{
    private static Dictionary<string, string?> Environment()
        => LiveContainer.EnvironmentFor(LiveRun.EnvironmentFor("100000000000000007", "data", preview: false, new LiveTestBot(1, "made-up", "test-bot.token")), "the bot token", "the http token");

    [Fact]
    public void No_value_is_on_the_command_line()
    {
        var arguments = LiveContainer.RunArguments("name", "chordly:latest", Environment());

        Assert.Contains("CHORDLY_DISCORD_TOKEN", arguments);
        Assert.Contains("CHORDLY_HTTP_TOKEN", arguments);
        Assert.Contains("CHORDLY_ALLOWED_GUILD_IDS", arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("the bot token", StringComparison.Ordinal) || argument.Contains("the http token", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.Contains("100000000000000007", StringComparison.Ordinal));
        Assert.Equal("chordly:latest", arguments[^1]);
    }

    [Fact]
    public void The_image_keeps_its_own_address_and_folder_and_only_this_machine_reaches_it()
    {
        var arguments = LiveContainer.RunArguments("name", "chordly:latest", Environment());

        Assert.DoesNotContain("CHORDLY_TRANSPORT", arguments);
        Assert.DoesNotContain("CHORDLY_HTTP_URL", arguments);
        Assert.DoesNotContain("CHORDLY_DATA_DIR", arguments);
        Assert.DoesNotContain("CHORDLY_DISCORD_TOKEN_FILE", arguments);
        Assert.Contains("127.0.0.1::8085", arguments);
        Assert.Equal("never", arguments[Array.IndexOf(arguments, "--pull") + 1]);
    }

    [Theory]
    [InlineData("127.0.0.1:49153\n", "http://127.0.0.1:49153/")]
    [InlineData("0.0.0.0:49153\n", null)]
    [InlineData("", null)]
    public void The_port_is_read_from_Dockers_answer(string answer, string? address)
        => Assert.Equal(address, LiveContainer.AddressIn(answer)?.ToString());

    /// <summary>Docker is given the token of the bot that runs and no other, neither another test bot's nor the member bot's.</summary>
    [Fact]
    public void Docker_gets_one_bots_token()
    {
        var environment = Environment();

        Assert.Equal("the bot token", environment["CHORDLY_DISCORD_TOKEN"]);
        Assert.All(LiveTestBot.NoTokens().Keys.Where(name => name != "CHORDLY_DISCORD_TOKEN"), name => Assert.True(environment.TryGetValue(name, out var value) && value is null, name));
    }

    /// <summary>What needs no token, such as removing the container, is run without any.</summary>
    [Fact]
    public void Docker_gets_no_token_for_the_rest()
    {
        IReadOnlyDictionary<string, string?>? given = null;

        _ = LiveContainer.DockerAsync(
            (_, _, environment) =>
            {
                given = environment;
                return Task.FromResult<LiveExit>(null!);
            },
            ["rm", "name"]);

        Assert.NotNull(given);
        Assert.All(LiveTestBot.NoTokens().Keys, name => Assert.True(given.TryGetValue(name, out var value) && value is null, name));
    }
}
