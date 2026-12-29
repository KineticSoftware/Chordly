using System.Text.Json;
using Chordly.Benchmarks.Harness;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Messages;

/// <summary>Allocation budgets for the search through one channel (R-071), against the benchmarks' made-up server.</summary>
public sealed class ChannelSearchAllocationTests : IDisposable
{
    private const string InNone = "in none of the messages";

    private readonly RestClient _rest = CannedDiscord.CreateClient();

    public void Dispose() => _rest.Dispose();

    [Fact]
    public async Task Looking_through_a_page_allocates_nothing()
    {
        using var page = await RawRest.GetChannelListAsync(
            _rest, $"/channels/{Fixtures.ChannelId}/messages", new(Fixtures.ChannelId), TestContext.Current.CancellationToken, "?limit=100");
        using var search = new ChannelSearch(InNone);

        Assert.Equal(0, AllocationMeter.PerHotCall(() => search.Add(page.Root, int.MaxValue), calls: 20));
    }

    [Fact]
    public void Looking_through_forwards_allocates_nothing()
    {
        var page = JsonElement.Parse(
            "[" + string.Join(',', Enumerable.Range(1, 100).Select(i => FakeDiscordHandler.ForwardJson((ulong)i, Fixtures.ChannelId, $"forwarded number {i}"))) + "]");
        using var search = new ChannelSearch(InNone);

        Assert.Equal(0, AllocationMeter.PerHotCall(() => search.Add(page, int.MaxValue), calls: 20));
    }

    [Fact]
    public void A_search_through_a_thousand_messages_allocates_its_requests_and_its_answer()
    {
        var none = PerSearch(InNone, out _);
        var some = PerSearch(MessageFixtures.Searched, out var length);

        Assert.True(length > 200_000, $"the answer is only {length} characters");
        Assert.True(none <= 30_000, $"a search with no matches allocated {none} bytes per call");

        // The room above the answer is for other tests, which use the same text builders at the same time.
        Assert.True(some <= none + (length * sizeof(char)) + 60_000, $"an answer of {length} characters allocated {some} bytes per call");
    }

    [Fact]
    public async Task A_search_that_failed_leaves_its_text_builder_for_the_next_one()
    {
        using var page = await RawRest.GetChannelListAsync(
            _rest, $"/channels/{Fixtures.ChannelId}/messages", new(Fixtures.ChannelId), TestContext.Current.CancellationToken, "?limit=100");

        // The matches of one page are about 25,000 characters. A builder that is not given back is made again for every search.
        var bytes = AllocationMeter.PerCall(() =>
        {
            using var search = new ChannelSearch(MessageFixtures.Searched);
            search.Add(page.Root, 1000);
        });

        Assert.True(bytes <= 10_000, $"a search that ended without its answer allocated {bytes} bytes");
    }

    /// <summary>Bytes for one search through 1,000 messages.</summary>
    private long PerSearch(string searchText, out int length)
    {
        var characters = 0;
        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole search runs on this thread, where it is measured.
                var search = ChannelSearch.RunAsync(_rest, new(Fixtures.ChannelId), searchText, 1000, CancellationToken.None);
                Assert.True(search.IsCompletedSuccessfully);
                characters = search.Result.Length;
            },
            calls: 3);
        length = characters;
        return bytes;
    }
}
