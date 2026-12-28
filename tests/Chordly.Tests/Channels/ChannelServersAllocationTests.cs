using Chordly.Channels;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Allocation budget for finding a channel's server (R-071).</summary>
public class ChannelServersAllocationTests
{
    [Fact]
    public async Task A_channel_that_is_known_costs_nothing()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "c"));
        var servers = new ChannelServers(discord.CreateClient());
        await servers.FindAsync(new(ChannelId), CancellationToken.None);

        var bytes = AllocationMeter.PerHotCall(() =>
        {
            var found = servers.FindAsync(new(ChannelId), CancellationToken.None);
            Assert.True(found.IsCompletedSuccessfully);
        });

        Assert.Equal(0, bytes);
    }
}
