using System.Text;
using Chordly.Benchmarks.Harness;
using Chordly.Members;
using Chordly.Server;
using Chordly.Tests.Support;

namespace Chordly.Tests.Common;

/// <summary>Allocation budgets for the reads that take Discord's JSON (R-071), against the benchmarks' made-up server.</summary>
public class RawReadsAllocationTests
{
    [Fact]
    public void Listing_a_thousand_members_costs_the_request_and_the_text()
    {
        using var rest = CannedDiscord.CreateClient();
        var length = 0;

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole call runs on this thread, where it is measured.
                var page = MemberLookup.PageAsync(rest, new(Fixtures.GuildId), 1000, after: null, CancellationToken.None);
                Assert.True(page.IsCompletedSuccessfully);
                length = page.Result.Length;
            },
            calls: 10);

        // Was about 1,100,000 bytes: NetCord's objects for each member, their users and their role lists.
        Assert.True(bytes <= (length * 4) + 10_000, $"Listing 1000 members allocated {bytes} bytes for {length * 2} bytes of text");
    }

    [Fact]
    public void The_server_overview_costs_its_requests_and_not_the_servers_roles_and_emojis()
    {
        using var rest = CannedDiscord.CreateClient();
        var sb = new StringBuilder(4_000);

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                sb.Clear();
                var overview = ServerDescriptions.ReadOverviewAsync(sb, rest, new(Fixtures.GuildId), CancellationToken.None);
                Assert.True(overview.IsCompletedSuccessfully);
            },
            calls: 20);

        // Was about 200,000 bytes: NetCord's object for the server holds every role, emoji and sticker.
        Assert.True(bytes <= 20_000, $"The server overview allocated {bytes} bytes");
    }
}
