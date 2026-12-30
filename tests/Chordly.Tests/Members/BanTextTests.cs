using Chordly.Members;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Members;

/// <summary>How bans are written.</summary>
public class BanTextTests
{
    [Theory]
    [InlineData(0, "")]
    [InlineData(60, " and deleted their messages from the last 60 seconds")]
    public void Deleting_messages_is_only_mentioned_when_asked_for(int seconds, string expected)
        => Assert.Equal(expected, BanText.Deleted(seconds));

    [Fact]
    public void A_bulk_ban_names_who_could_not_be_banned()
    {
        Assert.Equal("Banned 2 of 2 users.", BanText.Bulk(2, 2, [], string.Empty));
        Assert.Equal(
            "Banned 1 of 3 users and more. Could not ban: 7, 8 (Discord gives no reason; there may be no such user, or they are above the bot in the role hierarchy).",
            BanText.Bulk(1, 3, [7, 8], " and more"));
    }

    [Fact]
    public async Task Bans_are_listed_with_their_reasons()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/bans/5", FakeDiscordHandler.BanJson(5, "dana", null));
        var ban = await discord.CreateClient().GetGuildBanAsync(GuildId, 5, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("User dana (ID: 5) is banned. Reason: none given", BanText.One(ban));
        Assert.Equal("Retrieved 1 banned users:\n- dana (ID: 5) | Reason: none given", BanText.List([ban]));
        Assert.Equal("No banned users found.", BanText.List([]));
    }
}
