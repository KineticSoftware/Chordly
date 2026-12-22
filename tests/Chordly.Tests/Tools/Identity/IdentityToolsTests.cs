using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Identity;

/// <summary>get_bot_identity, edit_bot_identity and leave_server.</summary>
public class IdentityToolsTests
{
    private const ulong UserId = 222222222222222222;

    private static readonly ulong App = FakeDiscordHandler.BotId;

    private static readonly string DefaultGuild = GuildId.ToString();

    private static string Me => $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","global_name":null,"avatar":null,"bot":true}""";

    [Fact]
    public async Task The_bot_identity_can_list_its_servers_and_its_application()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", Me)
            .On(HttpMethod.Get, "/users/@me/guilds", $$"""[{"id":"{{GuildId}}","name":"Test Guild","icon":null,"owner":true,"permissions":"8","features":[]}]""")
            .On(HttpMethod.Get, "/oauth2/applications/@me", $$$"""{"id":"{{{App}}}","name":"Carl","description":"Helps out","verify_key":"k","bot_public":true,"owner":{"id":"{{{UserId}}}","username":"boss","discriminator":"0","avatar":null}}""");
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "get_bot_identity", ("include", "servers, application"));

        Assert.False(isError, text);
        Assert.Contains($"- Test Guild (ID: {GuildId}) [owner]", text, StringComparison.Ordinal);
        Assert.Contains($"Application: Carl (ID: {App})", text, StringComparison.Ordinal);
        Assert.Contains("owner: boss", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_bot_identity_refuses_an_unknown_extra()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "get_bot_identity", ("include", "secrets"));

        Assert.True(isError);
        Assert.Contains("include must be one of", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_bot_identity_sets_nickname_and_bio_together_and_needs_one_of_them()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", "Aurora", bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var both = await CallAsync(server, "edit_bot_identity", ("nickname", "Aurora"), ("bio", "Your helper"));
        var none = await CallAsync(server, "edit_bot_identity");

        Assert.False(both.IsError, both.Text);
        Assert.Contains("nickname in server", both.Text, StringComparison.Ordinal);
        Assert.Contains("bio in server", both.Text, StringComparison.Ordinal);
        Assert.Contains("Nothing to change", none.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Leaving_a_server_needs_its_id_and_names_the_server()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}", $$"""
                {"id":"{{GuildId}}","name":"Test Guild","icon":null,"splash":null,"discovery_splash":null,"owner_id":"555555555555555555","afk_channel_id":null,
                 "afk_timeout":300,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,"roles":[],"emojis":[],"features":[],
                 "mfa_level":0,"application_id":null,"system_channel_id":null,"system_channel_flags":0,"rules_channel_id":null,"vanity_url_code":null,
                 "description":null,"banner":null,"premium_tier":0,"premium_subscription_count":0,"preferred_locale":"en-US","public_updates_channel_id":null,
                 "nsfw_level":0,"premium_progress_bar_enabled":false,"stickers":[],"safety_alerts_channel_id":null}
                """)
            .On(HttpMethod.Delete, $"/users/@me/guilds/{GuildId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var noId = await CallAsync(server, "leave_server");
        var left = await CallAsync(server, "leave_server", ("guildId", GuildId.ToString()));

        Assert.True(noId.IsError);
        Assert.False(left.IsError, left.Text);
        Assert.Contains($"The bot left server **Test Guild** (ID: {GuildId})", left.Text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Set_bot_nickname_changes_the_bots_own_name_in_the_server()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me",
            FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", "Aurora", bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("nickname", "Aurora"), ("reason", "branding"));

        Assert.False(isError, text);
        Assert.Contains("is now 'Aurora'", text, StringComparison.Ordinal);
        Assert.Equal("Aurora", JsonElement.Parse(Assert.Single(discord.Requests).Body!).GetProperty("nick").GetString());
    }

    [Fact]
    public async Task Set_bot_nickname_with_an_empty_value_resets_it()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me",
            FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("nickname", ""));

        Assert.False(isError, text);
        Assert.Contains("was reset", text, StringComparison.Ordinal);
        Assert.Equal(string.Empty, JsonElement.Parse(Assert.Single(discord.Requests).Body!).GetProperty("nick").GetString());
    }

    [Fact]
    public async Task Set_bot_nickname_rejects_more_than_32_characters()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("nickname", new string('n', 33)));

        Assert.True(isError);
        Assert.Contains("at most 32", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Set_bot_nickname_names_the_permission_it_needs()
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("nickname", "Aurora"));

        Assert.True(isError);
        Assert.Contains("Change Nickname", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Set_bot_bio_updates_the_server_profile()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me",
            FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("bio", "Your friendly helper"));

        Assert.False(isError, text);
        Assert.Equal("Your friendly helper", JsonElement.Parse(Assert.Single(discord.Requests).Body!).GetProperty("bio").GetString());
    }

    [Fact]
    public async Task Get_bot_identity_shows_the_account_and_the_nickname()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","global_name":"Carl","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", "Aurora", bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_bot_identity");

        Assert.False(isError, text);
        Assert.Contains("Account name: carlbot", text, StringComparison.Ordinal);
        Assert.Contains("Nickname in server", text, StringComparison.Ordinal);
        Assert.Contains("Aurora", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_bot_identity_without_a_server_shows_only_the_account()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","global_name":null,"avatar":null,"bot":true}""");
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "get_bot_identity");

        Assert.False(isError, text);
        Assert.DoesNotContain("Nickname in server", text, StringComparison.Ordinal);
    }

    private static readonly string TinyPng = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52]);

    [Fact]
    public async Task Edit_bot_identity_sets_the_servers_avatar_and_banner_and_removes_them_with_an_empty_value()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", null, bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var set = await CallAsync(server, "edit_bot_identity", ("avatar", TinyPng), ("banner", TinyPng));
        using var withPictures = JsonDocument.Parse(discord.Requests.Last(r => r.Method == HttpMethod.Patch).Body!);
        var removed = await CallAsync(server, "edit_bot_identity", ("avatar", ""));
        using var without = JsonDocument.Parse(discord.Requests.Last(r => r.Method == HttpMethod.Patch).Body!);

        Assert.False(set.IsError, set.Text);
        Assert.Contains("avatar in server", set.Text, StringComparison.Ordinal);
        Assert.Contains("banner in server", set.Text, StringComparison.Ordinal);
        Assert.StartsWith("data:image/png;base64,", withPictures.RootElement.GetProperty("avatar").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("data:image/png;base64,", withPictures.RootElement.GetProperty("banner").GetString(), StringComparison.Ordinal);
        Assert.False(removed.IsError, removed.Text);
        Assert.Contains("avatar in server", removed.Text, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, without.RootElement.GetProperty("avatar").ValueKind);
        Assert.False(without.RootElement.TryGetProperty("banner", out _));
    }

    [Fact]
    public async Task A_bot_picture_that_is_not_an_image_is_refused_before_anything_is_sent()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("nickname", "Aurora"), ("avatar", Convert.ToBase64String("not a picture"u8.ToArray())));

        Assert.True(isError);
        Assert.Contains("avatar", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }
}
