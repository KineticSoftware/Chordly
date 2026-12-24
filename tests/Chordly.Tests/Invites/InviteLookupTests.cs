using Chordly.Invites;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Invites;

/// <summary>Finding the invites of a server.</summary>
public class InviteLookupTests
{
    [Fact]
    public async Task A_channels_invites_are_listed_after_checking_the_channel()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/5", FakeDiscordHandler.ChannelJson(5, 0, GuildId, "general"))
            .On(HttpMethod.Get, "/channels/5/invites", "[" + FakeDiscordHandler.InviteJson("abc123", 5) + "]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/invites", "[]");
        var rest = discord.CreateClient();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal("abc123", Assert.Single(await InviteLookup.ListAsync(rest, new(GuildId), new(5), token)).Code);
        Assert.Empty(await InviteLookup.ListAsync(rest, new(GuildId), null, token));
        Assert.Equal(3, discord.Requests.Count);
    }

    [Fact]
    public async Task An_invite_of_another_server_is_refused()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", 5, guildId: 7));
        var rest = discord.CreateClient();
        var token = TestContext.Current.CancellationToken;

        await InviteLookup.RequireInServerAsync(rest, new(7), "abc123", token);
        var refused = await Assert.ThrowsAsync<McpException>(() => InviteLookup.RequireInServerAsync(rest, new(GuildId), "abc123", token));

        Assert.Equal($"Invite abc123 does not belong to server {GuildId}.", refused.Message);
    }
}
