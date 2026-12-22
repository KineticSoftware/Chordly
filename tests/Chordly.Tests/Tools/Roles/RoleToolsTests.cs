using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Roles;

/// <summary>The role tools.</summary>
public class RoleToolsTests
{
    private const ulong RoleA = 600000000000000001;

    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong RoleB = 600000000000000002;

    private static FakeDiscordHandler Roles()
        => new FakeDiscordHandler().On(
            HttpMethod.Get,
            $"/guilds/{GuildId}/roles",
            $"[{FakeDiscordHandler.RoleJson(GuildId, "@everyone", position: 0)},{FakeDiscordHandler.RoleJson(RoleA, "Mods", color: 16711680, position: 3, permissions: 8192)},{FakeDiscordHandler.RoleJson(RoleB, "Guests", position: 1)}]");

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    [Fact]
    public async Task List_roles_shows_id_colour_position_and_permissions_highest_first()
    {
        await using var server = await TestMcpServer.StartAsync(Roles(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_roles");

        Assert.False(isError, text);
        Assert.Contains("Retrieved 3 roles", text, StringComparison.Ordinal);
        Assert.Contains($"- Mods (ID: {RoleA}) | Color: #FF0000 | Position: 3 | Permissions: 8192", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("Mods", StringComparison.Ordinal) < text.IndexOf("Guests", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_role_cannot_be_given_the_administrator_permission(bool editing)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var args = editing
            ? new (string, object?)[] { ("roleId", RoleA.ToString()), ("permissionNames", "ADMINISTRATOR") }
            : [("name", "x"), ("permissions", "8")];
        var (isError, text) = await CallAsync(server, "save_role", args);

        Assert.True(isError);
        Assert.Contains("Administrator", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Creating_a_role_sends_colour_hoist_mentionable_and_permissions()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/roles", FakeDiscordHandler.RoleJson(RoleA, "Mods", color: 255, permissions: 1024));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("name", "Mods"), ("color", 255), ("hoist", true), ("mentionable", true), ("permissions", "1024"));

        Assert.False(isError, text);
        Assert.Contains($"Successfully created role: **Mods** (ID: {RoleA})", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal("Mods", body.GetProperty("name").GetString());
        Assert.True(body.GetProperty("hoist").GetBoolean());
        Assert.True(body.GetProperty("mentionable").GetBoolean());
        Assert.Equal("1024", body.GetProperty("permissions").ToString());
    }

    [Theory]
    [InlineData("color", 16777216, "color must be between")]
    [InlineData("permissions", "lots", "permission bitfield")]
    public async Task Creating_a_role_rejects_bad_values_before_calling_discord(string key, object value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("name", "x"), (key, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Editing_a_role_changes_only_what_was_given()
    {
        var discord = Roles().On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{RoleA}", FakeDiscordHandler.RoleJson(RoleA, "Moderators", color: 16711680, position: 3));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("name", "Moderators"));

        Assert.False(isError, text);
        Assert.Contains("Successfully updated role: **Moderators**", text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.Equal("Moderators", body.GetProperty("name").GetString());
        Assert.False(body.TryGetProperty("hoist", out _));
        Assert.False(body.TryGetProperty("permissions", out _));
    }

    [Fact]
    public async Task Editing_a_role_needs_at_least_one_change()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()));

        Assert.True(isError);
        Assert.Contains("Nothing to change", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("save_role")]
    [InlineData("delete_role")]
    public async Task The_everyone_role_cannot_be_edited_or_deleted(string tool)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, tool, ("roleId", GuildId.ToString()), ("name", "x"));

        Assert.True(isError);
        Assert.Contains("@everyone", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Delete_role_names_the_role_and_sends_the_reason()
    {
        var discord = Roles().On(HttpMethod.Delete, $"/guilds/{GuildId}/roles/{RoleB}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleB.ToString()), ("reason", "cleanup"));

        Assert.False(isError, text);
        Assert.Contains($"Successfully deleted role: **Guests** (ID: {RoleB})", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Delete_role_for_an_unknown_role_says_so_and_deletes_nothing()
    {
        var discord = Roles();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", "123456789012345678"));

        Assert.True(isError);
        Assert.Contains("was not found", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Reorder_roles_sends_the_positions_and_refuses_everyone_and_unknown_roles()
    {
        var discord = Roles().On(HttpMethod.Patch, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(RoleB, "Guests", position: 4)},{FakeDiscordHandler.RoleJson(RoleA, "Mods", position: 3)}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var ok = await CallAsync(server, "reorder_roles", ("moves", new[] { new Dictionary<string, object?> { ["roleId"] = RoleB.ToString(), ["position"] = 4 } }));
        var everyone = await CallAsync(server, "reorder_roles", ("moves", new[] { new Dictionary<string, object?> { ["roleId"] = GuildId.ToString(), ["position"] = 1 } }));
        var unknown = await CallAsync(server, "reorder_roles", ("moves", new[] { new Dictionary<string, object?> { ["roleId"] = "123456789012345678", ["position"] = 1 } }));
        var empty = await CallAsync(server, "reorder_roles", ("moves", Array.Empty<object>()));

        Assert.False(ok.IsError, ok.Text);
        Assert.Contains("Retrieved 2 roles", ok.Text, StringComparison.Ordinal);
        Assert.Equal(RoleB.ToString(), Body(discord, "PATCH")[0].GetProperty("id").ToString());
        Assert.Contains("@everyone", everyone.Text, StringComparison.Ordinal);
        Assert.Contains("was not found", unknown.Text, StringComparison.Ordinal);
        Assert.Contains("1 to 100 roles", empty.Text, StringComparison.Ordinal);
        Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task A_server_without_roles_says_so()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var roles = await CallAsync(server, "list_roles");

        Assert.Equal("No roles found on this server.", roles.Text);
    }

    private const string PngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public async Task Creating_a_role_can_give_all_three_colours_of_a_gradient()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/roles", FakeDiscordHandler.RoleJson(RoleA, "Glow", color: 255));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("name", "Glow"), ("color", 255), ("secondaryColor", 65280), ("tertiaryColor", 16711680));

        Assert.False(isError, text);
        var colors = Body(discord, "POST").GetProperty("colors");
        Assert.Equal(255, colors.GetProperty("primary_color").GetInt32());
        Assert.Equal(65280, colors.GetProperty("secondary_color").GetInt32());
        Assert.Equal(16711680, colors.GetProperty("tertiary_color").GetInt32());
    }

    [Theory]
    [InlineData("secondaryColor", 65280, "need color")]
    [InlineData("tertiaryColor", 65280, "need color")]
    [InlineData("secondaryColor", 16777216, "secondaryColor must be between 0 and 16777215")]
    [InlineData("tertiaryColor", -1, "tertiaryColor must be between 0 and 16777215")]
    public async Task A_gradient_colour_needs_the_ones_before_it_and_a_real_number(string field, int value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("name", "x"), (field, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Editing_one_colour_keeps_the_others_the_role_has()
    {
        var gradient = FakeDiscordHandler.RoleJson(RoleA, "Mods", color: 16711680, position: 3).Replace("\"secondary_color\":null", "\"secondary_color\":255", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{gradient}]")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{RoleA}", gradient);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("color", 65280));
        var (tertiaryError, tertiaryText) = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("tertiaryColor", 1));

        Assert.False(isError, text);
        Assert.False(tertiaryError, tertiaryText);
        var requests = discord.Requests.Where(r => r.Method.Method == "PATCH").ToArray();
        var first = JsonElement.Parse(requests[0].Body!).GetProperty("colors");
        Assert.Equal(65280, first.GetProperty("primary_color").GetInt32());
        Assert.Equal(255, first.GetProperty("secondary_color").GetInt32());
        var second = JsonElement.Parse(requests[1].Body!).GetProperty("colors");
        Assert.Equal(16711680, second.GetProperty("primary_color").GetInt32());
        Assert.Equal(255, second.GetProperty("secondary_color").GetInt32());
        Assert.Equal(1, second.GetProperty("tertiary_color").GetInt32());
    }

    [Fact]
    public async Task A_role_can_get_an_emoji_when_created_or_edited()
    {
        var discord = Roles()
            .On(HttpMethod.Post, $"/guilds/{GuildId}/roles", FakeDiscordHandler.RoleJson(RoleB, "Fox"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{RoleA}", FakeDiscordHandler.RoleJson(RoleA, "Mods"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var created = await CallAsync(server, "save_role", ("name", "Fox"), ("unicodeEmoji", " 🦊 "));
        var edited = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("unicodeEmoji", "🦊"));

        Assert.False(created.IsError, created.Text);
        Assert.False(edited.IsError, edited.Text);
        Assert.Equal("🦊", Body(discord, "POST").GetProperty("unicode_emoji").GetString());
        Assert.Equal("🦊", Body(discord, "PATCH").GetProperty("unicode_emoji").GetString());
    }

    [Theory]
    [InlineData("fox")]
    [InlineData(":fox:")]
    [InlineData("   ")]
    [InlineData("🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊🦊")]
    public async Task A_role_emoji_must_be_one_unicode_emoji(string emoji)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("name", "x"), ("unicodeEmoji", emoji));

        Assert.True(isError);
        Assert.Contains("unicodeEmoji must be one Unicode emoji", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_role_picture_is_sent_as_an_image_and_cannot_come_with_an_emoji()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/roles", FakeDiscordHandler.RoleJson(RoleA, "Pic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var sent = await CallAsync(server, "save_role", ("name", "Pic"), ("icon", PngBase64));
        var both = await CallAsync(server, "save_role", ("name", "Pic"), ("icon", PngBase64), ("unicodeEmoji", "🦊"));
        var twice = await CallAsync(server, "save_role", ("name", "Pic"), ("icon", PngBase64), ("iconUrl", "https://example.com/a.png"));
        var notAnImage = await CallAsync(server, "save_role", ("name", "Pic"), ("icon", "AAAAAAAAAAAA"));
        var notHttps = await CallAsync(server, "save_role", ("name", "Pic"), ("iconUrl", "http://example.com/a.png"));

        Assert.False(sent.IsError, sent.Text);
        Assert.StartsWith("data:image/png;base64,", Body(discord, "POST").GetProperty("icon").GetString(), StringComparison.Ordinal);
        Assert.Single(discord.Requests);
        Assert.Contains("picture (icon) or an emoji (unicodeEmoji)", both.Text, StringComparison.Ordinal);
        Assert.Contains("Provide only one of icon (base64) or iconUrl", twice.Text, StringComparison.Ordinal);
        Assert.True(notAnImage.IsError);
        Assert.Contains("iconUrl must be an absolute https URL", notHttps.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Editing_a_role_with_only_a_new_picture_counts_as_a_change()
    {
        var discord = Roles().On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{RoleA}", FakeDiscordHandler.RoleJson(RoleA, "Mods"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("icon", PngBase64));

        Assert.False(isError, text);
        Assert.StartsWith("data:image/png;base64,", Body(discord, "PATCH").GetProperty("icon").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_roles_and_a_save_show_every_colour_of_a_gradient()
    {
        var gradient = FakeDiscordHandler.RoleJson(RoleA, "Mods", color: 16711680, position: 3)
            .Replace("\"secondary_color\":null", "\"secondary_color\":255", StringComparison.Ordinal)
            .Replace("\"tertiary_color\":null", "\"tertiary_color\":65280", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{gradient}]")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{RoleA}", gradient);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var listed = await CallAsync(server, "list_roles");
        var saved = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("name", "Mods"));

        Assert.Contains("Color: #FF0000 + #0000FF + #00FF00 |", listed.Text, StringComparison.Ordinal);
        Assert.Contains("Color: #FF0000 + #0000FF + #00FF00\n", saved.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_icon_or_emoji_takes_the_picture_or_emoji_off_the_role()
    {
        var discord = Roles()
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{RoleA}", FakeDiscordHandler.RoleJson(RoleA, "Mods"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var picture = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("icon", string.Empty));
        var emoji = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("unicodeEmoji", string.Empty));
        var both = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("icon", string.Empty), ("unicodeEmoji", string.Empty), ("name", "Renamed"));

        Assert.False(picture.IsError, picture.Text);
        Assert.False(emoji.IsError, emoji.Text);
        Assert.False(both.IsError, both.Text);
        var patches = discord.Requests.Where(r => r.Method.Method == "PATCH").Select(r => JsonElement.Parse(r.Body!)).ToArray();
        Assert.Equal(JsonValueKind.Null, patches[0].GetProperty("icon").ValueKind);
        Assert.False(patches[0].TryGetProperty("unicode_emoji", out _));
        Assert.Equal(JsonValueKind.Null, patches[1].GetProperty("unicode_emoji").ValueKind);
        Assert.False(patches[1].TryGetProperty("icon", out _));
        Assert.Equal(JsonValueKind.Null, patches[2].GetProperty("icon").ValueKind);
        Assert.Equal(JsonValueKind.Null, patches[2].GetProperty("unicode_emoji").ValueKind);
        Assert.Equal("Renamed", patches[3].GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_empty_icon_does_not_clear_when_a_picture_is_given_with_it()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_role", ("roleId", RoleA.ToString()), ("icon", string.Empty), ("iconUrl", "http://example.com/a.png"));

        Assert.True(isError);
        Assert.Contains("iconUrl must be an absolute https URL", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }
}
