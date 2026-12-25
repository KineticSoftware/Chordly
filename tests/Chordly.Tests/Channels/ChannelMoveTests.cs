using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>The moves of reorder_channels.</summary>
public class ChannelMoveTests
{
    [Fact]
    public void Each_move_becomes_a_position_in_the_order_given()
    {
        var positions = ChannelMove.ToPositions([new("1", Position: 3), new("2", ParentId: "9", LockPermissions: true)]);

        Assert.Equal([1UL, 2UL], positions.Select(p => p.Id));
        Assert.Equal(3, positions[0].Position);
        Assert.Equal(9UL, positions[1].ParentId);
        Assert.True(positions[1].LockPermissions);
    }

    [Fact]
    public void A_bad_move_is_named_by_its_place_in_the_list()
    {
        var empty = Assert.Throws<McpException>(() => ChannelMove.ToPositions([new("1", 1), null!]));
        var nothing = Assert.Throws<McpException>(() => ChannelMove.ToPositions([new("1", 1), new("2")]));
        var bad = Assert.Throws<McpException>(() => ChannelMove.ToPositions([new("x", 1)]));

        Assert.Equal("moves[1] is empty.", empty.Message);
        Assert.Equal("moves[1] needs a position, a parentId or both.", nothing.Message);
        Assert.StartsWith("moves[0].channelId", bad.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void The_list_holds_one_to_a_hundred_moves(int count)
        => Assert.Throws<McpException>(() => ChannelMove.ToPositions([.. Enumerable.Range(0, count).Select(i => new ChannelMove("1", i))]));

    [Fact]
    public async Task A_channel_the_server_does_not_have_is_refused()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{FakeDiscordHandler.ChannelJson(1, 0, GuildId, "a")}]");
        var channels = await discord.CreateClient().GetGuildChannelsAsync(GuildId, cancellationToken: CancellationToken.None);

        var ex = Assert.Throws<McpException>(() => ChannelMove.RequireInGuild(ChannelMove.ToPositions([new("1", 0), new("2", 1)]), channels, new(GuildId)));

        Assert.Equal($"Channel 2 was not found in server {GuildId}.", ex.Message);
    }
}
