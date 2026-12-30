using System.Net;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>Remembering which server a channel is in.</summary>
public class ChannelServersTests
{
    private static FakeDiscordHandler Discord()
        => new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/1", FakeDiscordHandler.ChannelJson(1, 0, GuildId, "a"))
            .On(HttpMethod.Get, "/channels/2", FakeDiscordHandler.ChannelJson(2, 0, 9, "b"))
            .On(HttpMethod.Get, "/channels/3", FakeDiscordHandler.DmChannelJson(3, 5));

    [Fact]
    public async Task Each_channel_is_asked_for_once()
    {
        var discord = Discord();
        var servers = new ChannelServers(discord.CreateClient());

        for (var round = 0; round < 2; round++)
        {
            Assert.Equal(GuildId, (await servers.FindAsync(new(1), CancellationToken.None))?.Value);
            Assert.Equal(9UL, (await servers.FindAsync(new(2), CancellationToken.None))?.Value);
            Assert.Null(await servers.FindAsync(new(3), CancellationToken.None));
        }

        string[] expected = ["/channels/1", "/channels/2", "/channels/3"];
        Assert.Equal(expected, discord.Requests.Select(r => r.PathAndQuery));
    }

    [Fact]
    public async Task A_failed_look_up_is_not_remembered()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/channels/1", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        var servers = new ChannelServers(discord.CreateClient());
        await Assert.ThrowsAsync<RestException>(async () => await servers.FindAsync(new(1), CancellationToken.None));

        discord.On(HttpMethod.Get, "/channels/1", FakeDiscordHandler.ChannelJson(1, 0, GuildId, "a"));

        Assert.Equal(GuildId, (await servers.FindAsync(new(1), CancellationToken.None))?.Value);
    }

    [Fact]
    public async Task The_memory_is_cleared_when_it_is_full()
    {
        var discord = Discord();
        var servers = new ChannelServers(discord.CreateClient()) { MaxRemembered = 2 };

        // 1 and 2 fill it, 3 clears it, so 1 has to be asked for again and 3 does not.
        foreach (ulong channel in new ulong[] { 1, 2, 3, 1, 3 })
        {
            await servers.FindAsync(new(channel), CancellationToken.None);
        }

        string[] expected = ["/channels/1", "/channels/2", "/channels/3", "/channels/1"];
        Assert.Equal(expected, discord.Requests.Select(r => r.PathAndQuery));
    }

    [Fact]
    public async Task A_channel_of_a_type_that_cannot_be_read_still_has_its_server()
    {
        // Read as a direct message, a message sent there would get a link that opens nothing.
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/channels/4", FakeDiscordHandler.ChannelJson(4, 99, GuildId, "new-kind"));
        var servers = new ChannelServers(discord.CreateClient());

        Assert.Equal(GuildId, (await servers.FindAsync(new(4), CancellationToken.None))?.Value);
    }
}
