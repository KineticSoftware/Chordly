using Chordly.Common;
using Chordly.Benchmarks.Harness;
using Chordly.Server;
using Chordly.Tests.Support;

namespace Chordly.Tests.Server;

/// <summary>Allocation budget for counting channels (R-071), against the benchmarks' made-up server.</summary>
public class ChannelCountsAllocationTests
{
    [Fact]
    public void Counting_five_hundred_channels_costs_the_request_and_not_the_channels()
    {
        using var rest = CannedDiscord.CreateClient();
        var reads = new NetCordReads(rest);

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole call runs on this thread, where it is measured.
                var count = ChannelCounts.GetAsync(reads, new(Fixtures.GuildId), CancellationToken.None);
                Assert.True(count.IsCompletedSuccessfully);
                Assert.Equal(ChannelFixtures.Categories, count.Result.Categories);
            },
            calls: 20);

        // Was about 1,214,000 bytes: 2,400 for each channel, most of it permission overwrites. What is left is one
        // request: 2,128 bytes, or 2,552 in a Debug build.
        Assert.True(bytes <= 4_000, $"Counting 500 channels allocated {bytes} bytes");
    }
}
