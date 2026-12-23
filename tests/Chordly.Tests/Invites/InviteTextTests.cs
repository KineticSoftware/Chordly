using Chordly.Invites;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Invites;

/// <summary>How invites are written.</summary>
public class InviteTextTests
{
    private static async Task<RestInvite> InviteAsync(string json)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", json);
        return await discord.CreateClient().GetInviteAsync("abc123", cancellationToken: TestContext.Current.CancellationToken);
    }

    private static async Task<InviteTargetUsersJobStatus> JobAsync(string error)
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Get, "/invites/abc123/target-users/job-status",
            $$"""{"status":2,"total_users":2,"processed_users":1,"created_at":"2026-12-01T10:00:00+00:00","completed_at":null,"error_message":{{error}}}""");
        return await discord.CreateClient().GetInviteTargetUsersJobStatusAsync("abc123", cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_new_invite_says_what_it_was_made_with()
    {
        Assert.Equal(
            "Created invite: https://discord.gg/abc\n  • Max Age: Never expires\n  • Max Uses: Unlimited\n  • Temporary membership: False",
            InviteText.Created("abc", 0, 0, false, [], []));
        Assert.Equal(
            "Created invite: https://discord.gg/abc\n  • Max Age: 60s\n  • Max Uses: 5\n  • Temporary membership: True\n  • Only usable by: 1, 2\n  • Gives roles: 3, 4",
            InviteText.Created("abc", 60, 5, true, [1, 2], [3, 4]));
    }

    [Fact]
    public async Task A_list_line_shows_uses_and_expiry_and_leaves_out_what_is_missing()
    {
        var full = await InviteAsync(FakeDiscordHandler.InviteJson("abc123", 5, uses: 2, maxUses: 3, maxAge: 60));
        var bare = await InviteAsync("""{"type":0,"code":"bare"}""");

        Assert.Equal(
            "Retrieved 2 active invites:\n- https://discord.gg/abc123 | Channel: general | By: alice | Uses: 2 | Max Uses: 3 | Max Age: 60s\n- https://discord.gg/bare | Uses: ? | Max Uses: Unlimited | Max Age: Never",
            InviteText.List([full, bare]));
        Assert.Equal("No active invites found on this server.", InviteText.List([]));
    }

    [Fact]
    public async Task One_invite_is_described_with_the_people_it_is_for_when_asked()
    {
        var invite = await InviteAsync(FakeDiscordHandler.InviteJson("abc123", 5));

        var expected = $"Invite: **abc123** (https://discord.gg/abc123)\nServer: Test Server (ID: {GuildId})\nChannel: general (ID: 5)\nCreated by: alice\nApproximate members: 10\nApproximate online: 5\nExpires: never";
        Assert.Equal(expected, InviteText.Details(invite, null));
        Assert.Equal(expected + "\nOnly usable by: 1", InviteText.Details(invite, "1"));
    }

    [Fact]
    public async Task A_long_list_of_people_is_cut_off()
    {
        var users = Enumerable.Range(1, InviteText.MaxListedTargets + 1).Select(i => (ulong)i).ToList();

        var text = InviteText.Targets(users, await JobAsync("\"boom\""));

        Assert.StartsWith("1, 2, 3, ", text, StringComparison.Ordinal);
        Assert.Contains(", 50 and more (first 50 shown)\n", text, StringComparison.Ordinal);
        Assert.EndsWith("(1 of 2 users), error: boom", text, StringComparison.Ordinal);
        Assert.StartsWith("everyone (no restriction)\nLast change to the list: ", InviteText.Targets([], await JobAsync("null")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_of_people_is_summed_up()
    {
        Assert.Equal("Invite abc is now restricted to 3 users.", InviteText.Retargeted("abc", 0, 0, 3));
        Assert.StartsWith("Invite abc: added 1 and removed 2 users.", InviteText.Retargeted("abc", 1, 2, 0), StringComparison.Ordinal);
    }
}
