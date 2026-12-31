using Chordly.Configuration;
using Chordly.Identity;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

public class LiveIdentityTests
{
    [Fact]
    public async Task A_profile_applied_at_the_start_is_written_with_the_words_the_run_waits_for()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot", bot: true));
        var folder = Directory.CreateTempSubdirectory("chordly-tests-");
        try
        {
            using var rest = discord.CreateClient();
            using var log = new StringWriter();
            await new IdentityApplier(rest, new IdentityStore(folder.FullName), log).ApplyAsync(
                new(GuildId), new BotIdentityOptions { ApplyOnStartup = true, Nickname = "x" }, TestContext.Current.CancellationToken);

            Assert.Contains("Applied the configured bot identity", log.ToString(), StringComparison.Ordinal);
            Assert.Contains("bot identity", log.ToString(), StringComparison.Ordinal); // what LiveIdentity keeps a line for
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_process_with_a_profile_is_held_to_the_test_server_and_leaves_out_what_is_not_given()
    {
        var environment = LiveIdentity.EnvironmentFor("100000000000000007", "data", new LiveTestBot(1, "made-up", "bot.token"), new LiveProfile("name", "about"));

        Assert.Equal("100000000000000007", environment["CHORDLY_ALLOWED_GUILD_IDS"]);
        Assert.Equal("data", environment["CHORDLY_DATA_DIR"]);
        Assert.Null(environment["CHORDLY_DISCORD_TOKEN"]);
        Assert.Equal(("true", "name", "about"), (environment["CHORDLY_BOT_APPLY_IDENTITY"], environment["CHORDLY_BOT_NICKNAME"], environment["CHORDLY_BOT_BIO"]));
        Assert.Null(environment["CHORDLY_BOT_AVATAR_PATH"]);
        Assert.Null(environment["CHORDLY_BOT_BANNER_PATH"]);
    }
}
