using Chordly.Benchmarks.Harness;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Tests.Support;
using NetCord;

namespace Chordly.Tests.Channels;

/// <summary>Allocation budget for the text of get_channel (R-071), against the benchmarks' made-up server.</summary>
public class OverwriteTextAllocationTests
{
    [Fact]
    public async Task Describing_a_channel_with_twenty_overwrites_costs_little_more_than_the_text()
    {
        using var rest = CannedDiscord.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;
        var channel = (IGuildChannel)await rest.GetChannelAsync(Fixtures.ChannelId, cancellationToken: cancellation);
        var roles = await rest.GetGuildRolesAsync(Fixtures.GuildId, cancellationToken: cancellation);
        Assert.Equal(ChannelFixtures.MaxOverwrites, channel.PermissionOverwrites.Count);
        var text = Describe();

        var bytes = AllocationMeter.PerCall(() => Describe(), 50);

        // 5,440 bytes for 5,108 bytes of text. Joined strings and lists of labels, and a new builder each call, cost about 14,000 more.
        Assert.True(bytes <= (text.Length * 2) + 1_000, $"Describing the channel allocated {bytes} bytes for {text.Length * 2} bytes of text");

        string Describe()
        {
            var sb = StringBuilders.Rent();
            ChannelDescriptions.AppendInfo(sb, channel);
            OverwriteText.Append(sb, channel.PermissionOverwrites.Values, roles);
            return StringBuilders.ToStringAndReturn(sb);
        }
    }
}
