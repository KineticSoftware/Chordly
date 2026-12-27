using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Invites;

/// <summary>Allocation budget for the invite list (R-071).</summary>
public class InviteTextAllocationTests
{
    [Fact]
    public async Task A_list_of_invites_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => FakeDiscordHandler.InviteJson($"code{i}", 5))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{McpTestHelpers.GuildId}/invites", json);
        var invites = (await discord.CreateClient().GetGuildInvitesAsync(McpTestHelpers.GuildId, cancellationToken: TestContext.Current.CancellationToken)).ToList();
        var text = Chordly.Invites.InviteText.List(invites);

        var bytes = AllocationMeter.PerCall(() => Chordly.Invites.InviteText.List(invites), 50);

        // Nothing is built besides the final string.
        Assert.True(bytes <= (text.Length * 2) + 1_000, $"InviteText.List(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }
}
