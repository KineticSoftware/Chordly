using System.Net;
using Chordly.Roles;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Roles;

/// <summary>Checking and sending what <c>save_role</c> asks for.</summary>
public class RoleSettingsTests
{
    private const ulong Role = 600000000000000001;

    private static Task<RoleSettings> ReadAsync(string? name = null, int? color = null, int? secondaryColor = null, string? icon = null, string? emoji = null, string? permissions = null)
        => RoleSettings.ReadAsync(name, color, secondaryColor, null, icon, null, emoji, null, null, null, permissions, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Nothing_given_changes_nothing_and_an_empty_icon_is_a_change()
    {
        Assert.True((await ReadAsync()).ChangesNothing);

        var cleared = await ReadAsync(icon: string.Empty);

        Assert.False(cleared.ChangesNothing);
        Assert.True(cleared.ClearPicture);
        Assert.False(cleared.ClearEmoji);
    }

    [Theory]
    [InlineData("8", null, "Refusing to give a role the Administrator permission.")]
    [InlineData(null, 0x1000000, "color must be between 0 and 16777215")]
    public async Task Administrator_and_a_colour_out_of_range_are_refused(string? permissions, int? color, string expected)
    {
        var error = await Assert.ThrowsAsync<McpException>(() => ReadAsync(permissions: permissions, color: color));

        Assert.StartsWith(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_colour_left_out_is_kept_from_the_role_and_a_new_role_needs_the_main_one()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(Role, "Mods", color: 255)}]");
        var roles = await discord.CreateClient().GetGuildRolesAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken);

        var colors = RoleSettings.BuildColors(null, 5, null, roles[0].Colors);

        Assert.Equal(255, colors!.PrimaryColor.RawValue);
        Assert.Equal(5, colors.SecondaryColor!.Value.RawValue);
        Assert.Null(RoleSettings.BuildColors(null, null, null, roles[0].Colors));
        Assert.Throws<McpException>(() => RoleSettings.BuildColors(null, 5, null, current: null));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" 🦊 ", "🦊")]
    public void The_emoji_is_trimmed_and_empty_means_none(string? given, string? expected)
        => Assert.Equal(expected, RoleSettings.RoleEmoji(given));

    [Fact]
    public async Task Taking_the_emoji_away_alone_sends_no_second_edit()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(Role, "Mods")}]")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{Role}", FakeDiscordHandler.RoleJson(Role, "Mods"), HttpStatusCode.OK);
        var settings = await ReadAsync(emoji: string.Empty);

        var role = await settings.ModifyAsync(discord.CreateClient(), new(GuildId), new(Role), null, TestContext.Current.CancellationToken);

        Assert.Equal("Mods", role.Name);
        Assert.Equal("""{"unicode_emoji":null}""", Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch).Body);
    }
}
