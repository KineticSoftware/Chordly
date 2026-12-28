using Chordly.Benchmarks.Harness;
using Chordly.Channels;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Channels;

/// <summary>Allocation budgets for the channel list (R-071), against the benchmarks' made-up server.</summary>
public sealed class ChannelListAllocationTests : IDisposable
{
    private readonly RestClient _rest = CannedDiscord.CreateClient();

    public void Dispose() => _rest.Dispose();

    [Theory]
    [InlineData(null)]
    [InlineData("channel-4")]
    [InlineData("in no name")]
    public void Listing_five_hundred_channels_allocates_its_request_and_its_answer(string? nameContains)
    {
        var length = 0;
        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole read runs on this thread, where it is measured.
                var read = ChannelList.ReadAsync(_rest, new(Fixtures.GuildId), null, null, nameContains, CancellationToken.None);
                Assert.True(read.IsCompletedSuccessfully);
                length = read.Result.Length;
            },
            calls: 20);

        // Was about 1,214,000 bytes for the channels as objects, before any text. Beside the answer this is one request: 1,500 bytes,
        // or 2,000 in a Debug build.
        Assert.True(bytes <= (length * sizeof(char)) + 4_000, $"an answer of {length} characters allocated {bytes} bytes");
    }
}
