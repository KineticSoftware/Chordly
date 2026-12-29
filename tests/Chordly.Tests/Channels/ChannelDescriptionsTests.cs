using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>What the channel tools say after a change.</summary>
public class ChannelDescriptionsTests
{
    [Theory]
    [InlineData(0, "Updated text channel: new (ID: 9)", "Deleted TEXT channel: c")]
    [InlineData(4, "Updated category channel: new (ID: 9)", "Deleted category: c")]
    public async Task Changes_are_answered_by_kind(int type, string updated, string deleted)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, type, GuildId, "c"));
        var channel = await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Equal(updated, ChannelDescriptions.Updated(channel, "new", new(9)));
        Assert.Equal(deleted, ChannelDescriptions.Deleted(channel));
    }

    [Theory]
    [InlineData(17)] // a lobby, which NetCord does not know
    [InlineData(99)] // a type that does not exist yet
    public async Task A_type_it_cannot_read_is_named_when_the_channel_is_in_the_server(int type)
    {
        var error = await RefusedAsync(FakeDiscordHandler.ChannelJson(ChannelId, type, GuildId, "c"));

        Assert.Equal($"Channel {ChannelId} is in server {GuildId}, but its type ({type}) is one Chordly cannot read.", error.Message);
    }

    [Theory]
    [InlineData(0, "\"guild_id\":\"5\",")] // a known type in another server
    [InlineData(99, "\"guild_id\":\"5\",")] // an unknown type in another server
    [InlineData(99, "")] // an unknown type in no server
    public async Task A_channel_outside_the_server_is_only_said_to_be_missing(int type, string server)
    {
        var error = await RefusedAsync($$"""{"id":"{{ChannelId}}","type":{{type}},{{server}}"name":"c","position":0,"permission_overwrites":[]}""");

        Assert.Equal($"Channel {ChannelId} was not found in server {GuildId}.", error.Message);
    }

    [Fact]
    public async Task A_directory_channel_is_still_returned()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 14, GuildId, "c"));

        var channel = await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Equal(ChannelId, channel.Id);
    }

    [Fact]
    public async Task A_channel_of_a_type_it_cannot_read_is_not_deleted()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 99, GuildId, "c"));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "delete_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("its type (99) is one Chordly cannot read", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    private static async Task<McpException> RefusedAsync(string channel)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", channel);

        return await Assert.ThrowsAsync<McpException>(
            () => ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None));
    }
}
