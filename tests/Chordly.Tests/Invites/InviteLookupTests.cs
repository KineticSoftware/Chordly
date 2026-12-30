using System.Net;
using Chordly.Invites;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord.Rest;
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
    public async Task An_invite_of_no_server_is_refused()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", """{"type":1,"code":"abc123","channel":{"id":"5","type":3,"name":"group"}}""");
        using var rest = discord.CreateClient();

        await Assert.ThrowsAsync<McpException>(() => InviteLookup.RequireInServerAsync(rest, new(GuildId), "abc123", TestContext.Current.CancellationToken));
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

    [Theory]
    [InlineData("abc123", true)]
    [InlineData("def456", false)]
    public async Task An_invite_discord_does_not_show_is_looked_for_in_the_servers_list(string listed, bool isTheirs)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/invites", "[" + FakeDiscordHandler.InviteJson(listed, 5) + "]");
        using var rest = discord.CreateClient();

        var check = InviteLookup.RequireInServerAsync(rest, new(GuildId), "abc123", TestContext.Current.CancellationToken);

        if (isTheirs)
        {
            await check;
        }
        else
        {
            Assert.Equal($"Invite abc123 does not belong to server {GuildId}.", (await Assert.ThrowsAsync<McpException>(() => check)).Message);
        }

        Assert.Equal(2, discord.Requests.Count);
    }

    [Theory]
    [InlineData(50013, HttpStatusCode.Forbidden, 2)] // nor may the bot see the list
    [InlineData(10006, HttpStatusCode.NotFound, 1)] // there is no such invite, so no need to look further
    public async Task Discords_own_error_is_passed_on(int code, HttpStatusCode status, int requests)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.Error(code, "No"), status)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/invites", FakeDiscordHandler.Error(50013, "No"), HttpStatusCode.Forbidden);
        using var rest = discord.CreateClient();

        var error = await Assert.ThrowsAsync<RestException>(() => InviteLookup.RequireInServerAsync(rest, new(GuildId), "abc123", TestContext.Current.CancellationToken));

        Assert.Equal(code, error.Error?.Code);
        Assert.Equal(requests, discord.Requests.Count);
    }
}
