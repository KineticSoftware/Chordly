using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Roles;

/// <summary>Allocation budgets for role answers (R-071).</summary>
public class RoleTextAllocationTests
{
    [Fact]
    public async Task A_list_of_two_hundred_fifty_roles_costs_little_more_than_the_text_itself()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 250).Select(i => FakeDiscordHandler.RoleJson((ulong)(700000000000000000 + i), $"role {i}", color: 255, position: i, permissions: 1024))) + "]";
        var rest = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", json).CreateClient();
        var roles = await rest.GetGuildRolesAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var text = Chordly.Roles.RoleText.List(roles);

        var bytes = AllocationMeter.PerCall(() => Chordly.Roles.RoleText.List(roles), 50);

        // Was about 133,800 bytes.
        Assert.True(bytes <= (text.Length * 2) + 8_000, $"Describe(250 roles) allocated {bytes} bytes for {text.Length * 2} bytes of text");
        Assert.Contains("role 250", text.Split('\n')[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_answer_after_saving_a_role_costs_little_more_than_the_text_itself()
    {
        var json = $"[{FakeDiscordHandler.RoleJson(700000000000000001, "role", color: 255, permissions: 1024)}]";
        var rest = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", json).CreateClient();
        var role = (await rest.GetGuildRolesAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken))[0];
        var text = Chordly.Roles.RoleText.Saved("updated", role);

        var bytes = AllocationMeter.PerCall(() => Chordly.Roles.RoleText.Saved("updated", role));

        // The final string only; an interpolated string around a second builder took more than twice that.
        Assert.True(bytes <= (text.Length * 2) + 64, $"Saved allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }
}
