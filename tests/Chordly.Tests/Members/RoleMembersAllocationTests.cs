using Chordly.Benchmarks.Harness;
using Chordly.Members;
using Chordly.Tests.Support;

namespace Chordly.Tests.Members;

/// <summary>Allocation budgets for the role scan (R-071), against the benchmarks' made-up server.</summary>
public class RoleMembersAllocationTests
{
    /// <summary>Bytes a scan of 20,000 members allocates.</summary>
    /// <param name="role">The role to look for.</param>
    /// <param name="limit">How many holders to list at most.</param>
    private static long Scan(ulong role, int limit)
    {
        using var rest = CannedDiscord.CreateClient();
        return AllocationMeter.PerCall(
            () =>
            {
                // The made-up server answers at once, so the whole scan runs on this thread, where it is measured.
                var scan = RoleMembers.ListAsync(rest, new(Fixtures.GuildId), new(role), limit, null, CancellationToken.None);
                Assert.True(scan.IsCompletedSuccessfully);
                Assert.Contains("Stopped after scanning 20000 members", scan.Result, StringComparison.Ordinal);
            },
            calls: 1);
    }

    [Fact]
    public void Scanning_members_costs_the_requests_and_the_holders_not_the_members_looked_at()
    {
        var bytes = Scan(RoleFixtures.Scanned, limit: 1000);

        // Was about 18,600,000 bytes: 935 for each of the 20,000 members. What is left is about
        // 272,000: the text for 400 holders, their names, and 22 requests.
        Assert.True(bytes <= 300_000, $"A scan of 20,000 members allocated {bytes} bytes");
    }
}
