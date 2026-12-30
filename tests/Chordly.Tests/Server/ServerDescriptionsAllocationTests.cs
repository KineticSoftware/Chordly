using System.Text;
using Chordly.Common;
using Chordly.Benchmarks.Harness;
using Chordly.Server;
using Chordly.Tests.Support;

namespace Chordly.Tests.Server;

/// <summary>Allocation budget for the overview of get_server (R-071), against the benchmarks' made-up server.</summary>
public class ServerDescriptionsAllocationTests
{
    [Fact]
    public void The_server_overview_costs_its_requests_and_not_the_servers_roles_and_emojis()
    {
        using var rest = CannedDiscord.CreateClient();
        var reads = new NetCordReads(rest);
        var sb = new StringBuilder(4_000);

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                sb.Clear();
                var overview = ServerDescriptions.ReadOverviewAsync(sb, reads, new(Fixtures.GuildId), CancellationToken.None);
                Assert.True(overview.IsCompletedSuccessfully);
            },
            calls: 20);

        // Was about 200,000 bytes: NetCord's object for the server holds every role, emoji and sticker. Measured 5,048, or
        // 6,184 in a Debug build.
        Assert.True(bytes <= 8_000, $"The server overview allocated {bytes} bytes");
    }
}
