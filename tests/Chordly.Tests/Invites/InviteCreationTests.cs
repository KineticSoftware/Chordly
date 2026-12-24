using Chordly.Invites;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Invites;

/// <summary>Creating invites.</summary>
public class InviteCreationTests
{
    [Fact]
    public async Task A_category_has_no_invite()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/channels/5", FakeDiscordHandler.ChannelJson(5, 4, GuildId, "cat"));

        await Assert.ThrowsAsync<McpException>(() => InviteCreation.CreateAsync(discord.CreateClient(), new(GuildId), new(5), new InviteProperties(), null, TestContext.Current.CancellationToken));

        Assert.Equal(HttpMethod.Get, Assert.Single(discord.Requests).Method);
    }

    [Fact]
    public async Task The_invite_is_created_on_the_checked_channel()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/5", FakeDiscordHandler.ChannelJson(5, 0, GuildId, "general"))
            .On(HttpMethod.Post, "/channels/5/invites", FakeDiscordHandler.InviteJson("abc123", 5));

        var invite = await InviteCreation.CreateAsync(discord.CreateClient(), new(GuildId), new(5), new InviteProperties { MaxAge = 60 }, "why", TestContext.Current.CancellationToken);

        Assert.Equal("abc123", invite.Code);
        Assert.Contains("\"max_age\":60", discord.Requests[^1].Body, StringComparison.Ordinal);
    }
}
