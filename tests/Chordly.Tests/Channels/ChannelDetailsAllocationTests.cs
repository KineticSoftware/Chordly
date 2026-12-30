using Chordly.Benchmarks.Harness;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Tests.Support;
using NetCord;

namespace Chordly.Tests.Channels;

/// <summary>Allocation budget for the text of get_channel (R-071), against the benchmarks' made-up server.</summary>
public class ChannelDetailsAllocationTests
{
    [Fact]
    public async Task Describing_a_channel_with_twenty_overwrites_costs_little_more_than_the_text()
    {
        using var rest = CannedDiscord.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;
        var channel = (IGuildChannel)await rest.GetChannelAsync(Fixtures.ChannelId, cancellationToken: cancellation);
        using var list = await new NetCordReads(rest).RolesAsync(new(Fixtures.GuildId), cancellation);
        var roles = list.Root;
        Assert.Equal(ChannelFixtures.MaxOverwrites, channel.PermissionOverwrites.Count);
        var text = ChannelDetails.Text(channel, roles, stage: null, members: null);

        var bytes = AllocationMeter.PerCall(() => ChannelDetails.Text(channel, roles, stage: null, members: null), 50);

        // Was about 23,300 bytes: a new builder for each call, and lists and joined strings for each permission set.
        Assert.True(bytes <= (text.Length * 2) + 1_000, $"Describing the channel allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }

    [Fact]
    public void Reading_a_channel_costs_its_requests_and_not_the_servers_roles()
    {
        using var rest = CannedDiscord.CreateClient();
        var reads = new NetCordReads(rest);

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                var read = ChannelDetails.ReadAsync(rest, reads, new(Fixtures.GuildId), new(Fixtures.ChannelId), CancellationToken.None);
                Assert.True(read.IsCompletedSuccessfully);
            },
            calls: 20);

        // Was about 55,000 bytes, most of it NetCord's objects for 150 roles.
        Assert.True(bytes <= 16_000, $"Reading a channel allocated {bytes} bytes");
    }
}
