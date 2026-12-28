using System.Text;
using Chordly.Benchmarks.Harness;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Messages;

/// <summary>Allocation budgets for the server-wide search (R-071), against the benchmarks' made-up server.</summary>
public sealed class MessageSearchAllocationTests : IDisposable
{
    private readonly RestClient _rest = CannedDiscord.CreateClient();
    private readonly MessageSearch _search = MessageSearch.Parse(new MessageSearchArguments { SearchText = MessageFixtures.Searched });

    public void Dispose() => _rest.Dispose();

    [Fact]
    public async Task Writing_a_hundred_hits_allocates_nothing_beyond_the_builder()
    {
        using var page = await _search.RunAsync(_rest, new(Fixtures.GuildId), 100, TestContext.Current.CancellationToken);
        StringBuilder sb = new(128 * 1024);

        var bytes = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            foreach (var message in page.Messages)
            {
                MessageFormatter.AppendJson(sb, message);
            }
        });

        // Was about 700,000 bytes, most of it the JSON nodes and a string for every field.
        Assert.True(bytes <= 64, $"AppendJson(100 hits) allocated {bytes} bytes per call");
    }

    [Fact]
    public void Fetching_a_hundred_hits_does_not_allocate_by_the_size_of_the_answers()
    {
        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole search runs on this thread, where it is measured.
                var search = _search.RunAsync(_rest, new(Fixtures.GuildId), 100, CancellationToken.None);
                Assert.True(search.IsCompletedSuccessfully);
                search.Result.Dispose();
            },
            calls: 50);

        // Was about 493,000 bytes, most of it copies of the four answers. What is left is four requests: 8,032 bytes, or 9,072 in a Debug build.
        Assert.True(bytes <= 12_000, $"RunAsync(100 hits) allocated {bytes} bytes per call");
    }
}
