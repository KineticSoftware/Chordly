using Chordly.Common;
using Chordly.Benchmarks.Harness;
using Chordly.Members;
using Chordly.Tests.Support;

namespace Chordly.Tests.Members;

/// <summary>Allocation budget for a page of members (R-071), against the benchmarks' made-up server.</summary>
public class MemberLookupAllocationTests
{
    [Fact]
    public void Listing_a_thousand_members_costs_the_request_and_the_text()
    {
        using var rest = CannedDiscord.CreateClient();
        var reads = new NetCordReads(rest);
        var length = 0;

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole call runs on this thread, where it is measured.
                var page = MemberLookup.PageAsync(reads, new(Fixtures.GuildId), 1000, after: null, CancellationToken.None);
                Assert.True(page.IsCompletedSuccessfully);
                length = page.Result.Length;
            },
            calls: 10);

        // Was about 1,100,000 bytes: NetCord's objects for each member, their users and their role lists. A string for each
        // name would add 100,000.
        Assert.True(bytes <= (length * 2) + 10_000, $"Listing 1000 members allocated {bytes} bytes for {length * 2} bytes of text");
    }
}
