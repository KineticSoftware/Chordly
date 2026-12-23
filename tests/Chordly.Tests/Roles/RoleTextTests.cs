using Chordly.Roles;
using Chordly.Tests.Support;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Roles;

/// <summary>How roles are written.</summary>
public class RoleTextTests
{
    private static async Task<IReadOnlyList<Role>> RolesAsync(string json)
        => await new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", json).CreateClient()
            .GetGuildRolesAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken);

    [Fact]
    public async Task The_list_has_the_highest_role_first_and_says_when_there_is_no_colour()
    {
        var roles = await RolesAsync($"[{FakeDiscordHandler.RoleJson(1, "Low", position: 1)},{FakeDiscordHandler.RoleJson(2, "High", color: 255, position: 2, permissions: 8)}]");

        Assert.Equal(
            "Retrieved 2 roles:\n- High (ID: 2) | Color: #0000FF | Position: 2 | Permissions: 8\n- Low (ID: 1) | Color: None | Position: 1 | Permissions: 0",
            RoleText.List(roles));
    }

    [Fact]
    public async Task A_saved_role_shows_every_colour_of_its_gradient()
    {
        var json = FakeDiscordHandler.RoleJson(2, "Shiny", color: 255, hoist: true, permissions: 1024)
            .Replace("\"secondary_color\":null,\"tertiary_color\":null", "\"secondary_color\":65280,\"tertiary_color\":16711680", StringComparison.Ordinal);
        var roles = await RolesAsync($"[{json}]");

        Assert.Equal(
            "Successfully created role: **Shiny** (ID: 2)\nColor: #0000FF + #00FF00 + #FF0000\nHoisted: True\nMentionable: False\nPermissions: 1024",
            RoleText.Saved("created", roles[0]));
    }
}
