using Chordly.Members;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Members;

/// <summary>Listing who has a role.</summary>
public class RoleMembersTests
{
    private const ulong Role = 600000000000000001;

    private const ulong UserId = 222222222222222222;

    private static async Task<GuildUser> MemberAsync()
        => await new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana")).CreateClient()
            .GetGuildUserAsync(GuildId, UserId, cancellationToken: TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_list_cut_at_the_limit_continues_after_the_last_holder_shown()
    {
        var text = RoleMembers.Describe([await MemberAsync()], "Mods (ID: 1)", total: 3, after: null, scanned: 2, last: null);

        Assert.StartsWith("Retrieved 1 members with the role Mods (ID: 1):\n- dana", text, StringComparison.Ordinal);
        Assert.EndsWith($"\n3 members have this role in total.\nThere are more: call again with after={UserId}.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scan_that_hit_its_bound_continues_after_the_last_member_scanned()
    {
        var text = RoleMembers.Describe([], "Mods (ID: 1)", total: 3, after: new(7), scanned: RoleMembers.MaxScan, last: new(99));

        Assert.Equal(
            "None of the 20000 members scanned after 7 have the role Mods (ID: 1).\n3 members have this role in total."
                + "\nStopped after scanning 20000 members (up to ID 99), not the whole list: call again with after=99 to continue.",
            text);
    }

    [Fact]
    public async Task A_role_the_server_does_not_have_is_refused()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", "[]");

        var error = await Assert.ThrowsAsync<McpException>(() => RoleMembers.ListAsync(discord.CreateClient(), new(GuildId), new(Role), 10, null, TestContext.Current.CancellationToken));

        Assert.Equal($"Role {Role} was not found in server {GuildId}.", error.Message);
    }
}
