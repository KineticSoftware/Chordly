using System.Net;
using System.Text.Json;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Tests.Support;
using Chordly.Tools.Server;
using Microsoft.Extensions.Options;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Server;

/// <summary>get_server, edit_server, prune_members, templates and integrations.</summary>
public class ServerToolsTests
{
    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong UserId = 222222222222222222;

    private static FakeDiscordHandler WithGuild(FakeDiscordHandler? discord = null)
        => (discord ?? new FakeDiscordHandler())
            .On(HttpMethod.Get, $"/guilds/{GuildId}", $$"""
                {"id":"{{GuildId}}","name":"Test Guild","icon":null,"splash":null,"discovery_splash":null,"owner_id":"555555555555555555","afk_channel_id":null,
                 "afk_timeout":300,"verification_level":2,"default_message_notifications":1,"explicit_content_filter":2,"roles":[],"emojis":[],"features":[],
                 "mfa_level":0,"application_id":null,"system_channel_id":null,"system_channel_flags":0,"rules_channel_id":null,"vanity_url_code":null,
                 "description":"A test","banner":null,"premium_tier":2,"premium_subscription_count":7,"preferred_locale":"en-US","public_updates_channel_id":null,
                 "nsfw_level":0,"premium_progress_bar_enabled":false,"stickers":[],"approximate_member_count":42,"safety_alerts_channel_id":null}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $$"""[{"id":"1","type":0,"guild_id":"{{GuildId}}","name":"general","position":0}]""")
            .On(HttpMethod.Get, "/users/555555555555555555", """{"id":"555555555555555555","username":"theowner","discriminator":"0","avatar":null}""");

    private static string TemplateJson(string code = "abc123", string name = "Starter", bool dirty = false)
        => $$$"""
            {"code":"{{{code}}}","name":"{{{name}}}","description":"d","usage_count":2,"creator_id":"{{{UserId}}}",
             "creator":{"id":"{{{UserId}}}","username":"owner","discriminator":"0","avatar":null},
             "created_at":"2024-01-01T00:00:00+00:00","updated_at":"2024-01-02T00:00:00+00:00","source_guild_id":"{{{GuildId}}}",
             "serialized_source_guild":{"name":"Test","description":null,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,
               "preferred_locale":"en-US","afk_timeout":300,"roles":[],"channels":[],"afk_channel_id":null,"system_channel_id":null,"system_channel_flags":0},
             "is_dirty":{{{dirty.ToString().ToLowerInvariant()}}}}
            """;

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    [Fact]
    public async Task Get_server_shows_the_settings_and_description()
    {
        await using var server = await TestMcpServer.StartAsync(WithGuild(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server");

        Assert.False(isError, text);
        Assert.Contains("Verification level: Medium", text, StringComparison.Ordinal);
        Assert.Contains("Default notifications: OnlyMentions", text, StringComparison.Ordinal);
        Assert.Contains("Content filter: AllUsers", text, StringComparison.Ordinal);
        Assert.Contains("Description: A test", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "Text")]
    [InlineData(21, "Text")] // an application channel, which NetCord makes a kind of text channel
    [InlineData(5, "Announcement")]
    [InlineData(15, "Forum")]
    [InlineData(16, "Media")]
    [InlineData(2, "Voice")]
    [InlineData(13, "Stage")]
    [InlineData(4, "Categories")]
    [InlineData(10, null)] // the three types of thread, which Discord leaves out of this list
    [InlineData(11, null)]
    [InlineData(12, null)]
    [InlineData(14, null)] // a directory, which only student hubs have
    [InlineData(99, null)] // a type that does not exist yet
    public async Task Each_type_of_channel_has_its_own_count(int type, string? counted)
    {
        var discord = WithGuild().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{FakeDiscordHandler.ChannelJson(8, type, GuildId, "c")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, answer) = await CallAsync(server, "get_server");

        Assert.False(isError, answer);
        string[] names = ["Text", "Announcement", "Forum", "Media", "Voice", "Stage", "Categories"];
        var expected = string.Concat(names.Select(name => $" - {name}: {(name == counted ? 1 : 0)}\n"));
        Assert.Contains($"Channels:\n{expected}Boosts:", answer.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_server_adds_the_requested_extras_and_reports_one_it_cannot_read_in_place()
    {
        var discord = WithGuild()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/vanity-url", """{"code":"cool","uses":4}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/templates", $"[{TemplateJson(dirty: true)}]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/prune", """{"pruned":3}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/integrations", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server", ("include", "vanity_url, templates,prune_estimate,integrations"), ("pruneDays", 14));

        Assert.False(isError, text);
        Assert.Contains("discord.gg/cool (4 uses)", text, StringComparison.Ordinal);
        Assert.Contains("Starter | code abc123 | used 2 times | has unsynced changes", text, StringComparison.Ordinal);
        Assert.Contains("3 members inactive for 14 days", text, StringComparison.Ordinal);
        Assert.Contains("Integrations: not available.", text, StringComparison.Ordinal);
        Assert.Contains("Manage Server", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/guilds/{GuildId}/prune?days=14");
    }

    [Theory]
    [InlineData("templates", "Templates", "templates")]
    [InlineData("vanity_url", "Vanity URL", "vanity-url")]
    public async Task Get_server_reports_a_50001_section_in_place_and_names_the_permission(string include, string title, string route)
    {
        // Real Discord answers both with 50001: templates when a channel is hidden from the bot, a vanity URL on a server that
        // cannot have one (finding F-044).
        var discord = WithGuild()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/{route}", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server", ("include", include));

        Assert.False(isError, text);
        Assert.Contains($"{title}: not available.", text, StringComparison.Ordinal);
        Assert.Contains("Discord refused access.", text, StringComparison.Ordinal);
        Assert.Contains("Manage Server", text, StringComparison.Ordinal);
        Assert.Equal(include == "templates", text.Contains("view every channel of the server", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Get_server_shows_the_preview_widget_welcome_screen_onboarding_integrations_and_regions()
    {
        var discord = WithGuild()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/preview", $$"""
                {"id":"{{GuildId}}","name":"Test Guild","icon":null,"splash":null,"discovery_splash":null,"emojis":[],"features":["COMMUNITY"],
                 "approximate_member_count":42,"approximate_presence_count":7,"description":null,"stickers":[]}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/widget", """{"enabled":true,"channel_id":"555000000000000001"}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/widget.json", $$"""{"id":"{{GuildId}}","name":"Test Guild","instant_invite":"https://discord.gg/x","channels":[],"members":[],"presence_count":3}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/welcome-screen", """
                {"description":"Hello","welcome_channels":[{"channel_id":"555000000000000001","description":"Start here","emoji_id":null,"emoji_name":"wave"}]}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/onboarding", $$"""
                {"guild_id":"{{GuildId}}","prompts":[{"id":"1","type":0,"options":[],"title":"Pick a role","single_select":false,"required":true,"in_onboarding":true}],
                 "default_channel_ids":["555000000000000001"],"enabled":true,"mode":0}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/integrations", $$"""[{"id":"7","name":"Twitch","type":"twitch","enabled":true},{"id":"8","name":"YouTube","type":"youtube","enabled":false}]""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/regions", """[{"id":"us-east","name":"US East","optimal":true,"deprecated":false,"custom":false},{"id":"old","name":"Old","optimal":false,"deprecated":true,"custom":false}]""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server", ("include", "preview, widget, welcome_screen, onboarding, integrations, voice_regions"));

        Assert.False(isError, text);
        Assert.Contains("Approximate members: 42, online: 7", text, StringComparison.Ordinal);
        Assert.Contains("Features: COMMUNITY", text, StringComparison.Ordinal);
        Assert.Contains("Enabled: True, invite channel: 555000000000000001", text, StringComparison.Ordinal);
        Assert.Contains("Online: 3, voice channels: 0, invite: https://discord.gg/x", text, StringComparison.Ordinal);
        Assert.Contains("Description: Hello", text, StringComparison.Ordinal);
        Assert.Contains("Channel 555000000000000001: Start here wave", text, StringComparison.Ordinal);
        Assert.Contains("Question \"Pick a role\" (0 options, required)", text, StringComparison.Ordinal);
        Assert.Contains("default channels: 555000000000000001", text, StringComparison.Ordinal);
        Assert.Contains("Twitch (ID: 7) |", text, StringComparison.Ordinal);
        Assert.Contains("| enabled", text, StringComparison.Ordinal);
        Assert.Contains("YouTube (ID: 8) |", text, StringComparison.Ordinal);
        Assert.Contains("| disabled", text, StringComparison.Ordinal);
        Assert.Contains("US East (us-east) optimal", text, StringComparison.Ordinal);
        Assert.Contains("Old (old) deprecated", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_server_skips_the_widget_details_when_the_widget_is_off_and_says_none_for_empty_lists()
    {
        var discord = WithGuild()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/widget", """{"enabled":false,"channel_id":null}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/integrations", "[]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/regions", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server", ("include", "widget,integrations,voice_regions"));

        Assert.False(isError, text);
        Assert.Contains("Enabled: False, invite channel: none", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.PathAndQuery.EndsWith("/widget.json", StringComparison.Ordinal));
        Assert.Contains("Integrations:\n - none", text, StringComparison.Ordinal);
        Assert.Contains("Voice regions:\n - none", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_server_sends_a_description_a_cleared_description_a_locale_and_the_boost_bar()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"Test"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("description", "Hi"), ("preferredLocale", " en-GB "), ("premiumProgressBar", true));
        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal("Hi", body.GetProperty("description").GetString());
        Assert.Equal("en-GB", body.GetProperty("preferred_locale").GetString());
        Assert.True(body.GetProperty("premium_progress_bar_enabled").GetBoolean());

        (isError, text) = await CallAsync(server, "edit_server", ("description", ""));
        Assert.False(isError, text);
        Assert.Equal(JsonValueKind.Null, Body(discord, "PATCH").GetProperty("description").ValueKind);
    }

    [Theory]
    [InlineData("welcomeScreen", "needs at least one of enabled, description or channels")]
    [InlineData("widget", "needs at least one of enabled or channelId")]
    [InlineData("onboarding", "needs at least one of enabled, mode or defaultChannelIds")]
    public async Task Edit_server_refuses_an_empty_block(string key, string expected)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", (key, new Dictionary<string, object?>()));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_template_refuses_a_description_over_120_characters()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_template", ("name", "Starter"), ("description", new string('x', 121)));

        Assert.True(isError);
        Assert.Contains("allows at most 120", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_server_refuses_an_unknown_extra_before_calling_discord()
    {
        var discord = WithGuild();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server", ("include", "roles"));

        Assert.True(isError);
        Assert.Contains("include 'roles' is not known", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_server_sends_only_the_fields_given_and_clears_a_channel_with_an_empty_string()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"Renamed"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "edit_server",
            ("name", "Renamed"), ("verificationLevel", "very high"), ("defaultNotifications", "only_mentions"), ("contentFilter", "all_members"),
            ("afkChannelId", ""), ("afkTimeoutSeconds", 900), ("systemChannelId", "555000000000000001"), ("reason", "tidy"));

        Assert.False(isError, text);
        Assert.Contains("Updated server **Renamed**", text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.Equal("Renamed", body.GetProperty("name").GetString());
        Assert.Equal(4, body.GetProperty("verification_level").GetInt32());
        Assert.Equal(1, body.GetProperty("default_message_notifications").GetInt32());
        Assert.Equal(2, body.GetProperty("explicit_content_filter").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("afk_channel_id").ValueKind);
        Assert.Equal(900, body.GetProperty("afk_timeout").GetInt32());
        Assert.Equal("555000000000000001", body.GetProperty("system_channel_id").GetString());
        Assert.False(body.TryGetProperty("description", out _));
    }

    [Theory]
    [InlineData("verificationLevel", "extreme", "verificationLevel must be one of")]
    [InlineData("afkTimeoutSeconds", 61, "must be 60, 300")]
    [InlineData("name", "x", "between 2 and 100")]
    [InlineData("afkChannelId", "voice", "afkChannelId")]
    public async Task Edit_server_rejects_bad_values_before_calling_discord(string key, object value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", (key, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_server_needs_at_least_one_change()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server");

        Assert.True(isError);
        Assert.Contains("Nothing to change", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_server_changes_the_widget_welcome_screen_and_onboarding_through_their_own_routes()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/widget", """{"enabled":true,"channel_id":"555000000000000001"}""")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/welcome-screen", """{"description":"Hi","welcome_channels":[]}""")
            .On(HttpMethod.Put, $"/guilds/{GuildId}/onboarding", $$"""{"guild_id":"{{GuildId}}","prompts":[],"default_channel_ids":["555000000000000001"],"enabled":true,"mode":1}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "edit_server",
            ("widget", new Dictionary<string, object?> { ["enabled"] = true, ["channelId"] = "555000000000000001" }),
            ("welcomeScreen", new Dictionary<string, object?>
            {
                ["description"] = "Hi",
                ["channels"] = new[] { new Dictionary<string, object?> { ["channelId"] = "555000000000000001", ["description"] = "Start here", ["emojiName"] = "👋" } },
            }),
            ("onboarding", new Dictionary<string, object?> { ["enabled"] = true, ["mode"] = "advanced", ["defaultChannelIds"] = "555000000000000001" }));

        Assert.False(isError, text);
        Assert.Contains("widget, welcome screen, onboarding", text, StringComparison.Ordinal);
        Assert.True(JsonElement.Parse(discord.Requests.Single(r => r.PathAndQuery.EndsWith("/widget", StringComparison.Ordinal)).Body!).GetProperty("enabled").GetBoolean());
        Assert.Equal("Start here", JsonElement.Parse(discord.Requests.Single(r => r.PathAndQuery.EndsWith("/welcome-screen", StringComparison.Ordinal)).Body!)
            .GetProperty("welcome_channels")[0].GetProperty("description").GetString());
        Assert.Equal(1, JsonElement.Parse(discord.Requests.Single(r => r.PathAndQuery.EndsWith("/onboarding", StringComparison.Ordinal)).Body!).GetProperty("mode").GetInt32());
    }

    [Fact]
    public async Task A_failure_after_a_first_change_says_what_was_already_changed()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Patch, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"Renamed"}""")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/widget", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("name", "Renamed"), ("widget", new Dictionary<string, object?> { ["enabled"] = true }));

        Assert.True(isError);
        Assert.Contains("Already changed: name. Then it failed:", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_welcome_screen_with_more_than_five_channels_is_refused()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var channel = new Dictionary<string, object?> { ["channelId"] = "555000000000000001", ["description"] = "x" };

        var (isError, text) = await CallAsync(server, "edit_server", ("welcomeScreen", new Dictionary<string, object?> { ["channels"] = Enumerable.Repeat(channel, 6).ToArray() }));

        Assert.True(isError);
        Assert.Contains("at most 5 channels", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Prune_only_counts_by_default_and_removes_when_dry_run_is_off()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/prune", """{"pruned":5}""")
            .On(HttpMethod.Post, $"/guilds/{GuildId}/prune", """{"pruned":5}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var dry = await CallAsync(server, "prune_members", ("days", 10), ("includeRoleIds", "600000000000000001"));
        Assert.False(dry.IsError, dry.Text);
        Assert.Contains("Dry run: 5 members", dry.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Post);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/guilds/{GuildId}/prune?days=10&include_roles=600000000000000001");

        var real = await CallAsync(server, "prune_members", ("days", 10), ("dryRun", false), ("reason", "cleanup"));
        Assert.False(real.IsError, real.Text);
        Assert.Contains("Removed 5 members", real.Text, StringComparison.Ordinal);
        Assert.Equal(10, Body(discord, "POST").GetProperty("days").GetInt32());
    }

    [Fact]
    public async Task Prune_rejects_days_outside_one_to_thirty()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "prune_members", ("days", 31), ("dryRun", false));

        Assert.True(isError);
        Assert.Contains("between 1 and 30", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Save_template_creates_edits_and_syncs()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Post, $"/guilds/{GuildId}/templates", TemplateJson())
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/templates/abc123", TemplateJson(name: "Renamed"))
            .On(HttpMethod.Put, $"/guilds/{GuildId}/templates/abc123", TemplateJson(name: "Renamed"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var created = await CallAsync(server, "save_template", ("name", "Starter"), ("description", "d"));
        var edited = await CallAsync(server, "save_template", ("code", "abc123"), ("name", "Renamed"), ("sync", true));

        Assert.False(created.IsError, created.Text);
        Assert.Contains("Created template **Starter** (code abc123). Link: https://discord.new/abc123", created.Text, StringComparison.Ordinal);
        Assert.False(edited.IsError, edited.Text);
        Assert.Contains("Updated template **Renamed**", edited.Text, StringComparison.Ordinal);
        Assert.Contains("synced with the server", edited.Text, StringComparison.Ordinal);
        Assert.Equal("Renamed", Body(discord, "PATCH").GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("widget", "enabled", true, """{"enabled":true}""")]
    [InlineData("widget", "channelId", "555000000000000001", """{"channel_id":"555000000000000001"}""")]
    [InlineData("widget", "channelId", "", """{"channel_id":null}""")]
    [InlineData("welcomeScreen", "enabled", false, """{"enabled":false}""")]
    [InlineData("welcomeScreen", "description", "Hi", """{"description":"Hi"}""")]
    [InlineData("onboarding", "mode", "advanced", """{"mode":1}""")]
    public async Task A_change_to_one_part_of_a_setting_does_not_send_the_others(string setting, string name, object value, string expected)
    {
        // A null would clear what is there (finding F-051).
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/widget", """{"enabled":true,"channel_id":null}""")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/welcome-screen", """{"description":"Hi","welcome_channels":[]}""")
            .On(HttpMethod.Put, $"/guilds/{GuildId}/onboarding", $$"""{"guild_id":"{{GuildId}}","prompts":[],"default_channel_ids":[],"enabled":false,"mode":1}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", (setting, new Dictionary<string, object?> { [name] = value }));

        Assert.False(isError, text);
        Assert.Equal(expected, Assert.Single(discord.Requests).Body);
    }

    [Fact]
    public async Task A_50001_from_save_template_is_an_error_that_names_the_permission()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Post, $"/guilds/{GuildId}/templates", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_template", ("name", "Starter"), ("description", "d"));

        Assert.True(isError);
        Assert.Contains("Missing Access (Discord error 50001)", text, StringComparison.Ordinal);
        Assert.Contains("this tool needs: Manage Server.", text, StringComparison.Ordinal);
        Assert.Contains("view every channel of the server", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_50001_on_a_change_to_a_template_names_the_channels_only_for_a_sync(bool sync, bool named)
    {
        var refused = FakeDiscordHandler.Error(50001, "Missing Access");
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/templates/abc123", refused, HttpStatusCode.Forbidden)
            .On(HttpMethod.Put, $"/guilds/{GuildId}/templates/abc123", refused, HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_template", sync ? [("code", "abc123"), ("sync", true)] : [("code", "abc123"), ("name", "Renamed")]);

        Assert.True(isError);
        Assert.Equal(named, text.Contains("view every channel of the server", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public async Task A_change_with_a_sync_says_which_of_the_two_was_refused(bool changeRefused, bool channelsNamed, bool changeSaved)
    {
        var refused = FakeDiscordHandler.Error(50001, "Missing Access");
        var discord = new FakeDiscordHandler().On(HttpMethod.Put, $"/guilds/{GuildId}/templates/abc123", refused, HttpStatusCode.Forbidden);
        if (changeRefused)
        {
            discord.On(HttpMethod.Patch, $"/guilds/{GuildId}/templates/abc123", refused, HttpStatusCode.Forbidden);
        }
        else
        {
            discord.On(HttpMethod.Patch, $"/guilds/{GuildId}/templates/abc123", TemplateJson(name: "Renamed"));
        }

        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_template", ("code", "abc123"), ("name", "Renamed"), ("sync", true));

        Assert.True(isError);
        Assert.Equal(channelsNamed, text.Contains("view every channel of the server", StringComparison.Ordinal));
        Assert.Equal(changeSaved, text.Contains("was saved", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_sync_that_fails_after_a_change_says_the_change_was_saved_whatever_the_failure()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/templates/abc123", TemplateJson(name: "Renamed"))
            .On(HttpMethod.Put, $"/guilds/{GuildId}/templates/abc123", FakeDiscordHandler.Error(0, "Internal Server Error"), HttpStatusCode.InternalServerError);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_template", ("code", "abc123"), ("name", "Renamed"), ("sync", true));

        Assert.True(isError);
        Assert.Contains("Discord API error 500", text, StringComparison.Ordinal);
        Assert.Contains("was saved", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "Starter", false)]
    [InlineData("abc123", "Renamed", false)]
    [InlineData("abc123", null, true)]
    public async Task A_cancelled_save_template_asks_Discord_for_nothing(string? code, string? name, bool sync)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Post, $"/guilds/{GuildId}/templates", TemplateJson())
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/templates/abc123", TemplateJson())
            .On(HttpMethod.Put, $"/guilds/{GuildId}/templates/abc123", TemplateJson());
        var tools = new TemplateTools(discord.CreateClient(), new GuildResolver(Options.Create(new ChordlyOptions())));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => tools.SaveTemplate(code, DefaultGuild, name, sync: sync, cancellationToken: new CancellationToken(canceled: true)));

        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData(false, "name is required")]
    [InlineData(true, "Nothing to change")]
    public async Task Save_template_checks_what_it_needs(bool withCode, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_template", withCode ? [("code", "abc123")] : []);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("save_template", "../bans/700000000000000002")]
    [InlineData("save_template", "../members/700000000000000002/roles/700000000000000003")]
    [InlineData("delete_template", "../../../channels/700000000000000004")]
    public async Task A_template_code_that_would_change_the_address_is_refused_and_nothing_is_sent(string tool, string code)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, tool, tool == "save_template" ? [("code", code), ("sync", true)] : [("code", code)]);

        Assert.True(isError);
        Assert.Contains("is not a template code", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Delete_template_names_it_and_remove_integration_calls_the_integration_route()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/templates/abc123", TemplateJson())
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/integrations/700000000000000001", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var template = await CallAsync(server, "delete_template", ("code", "abc123"));
        var integration = await CallAsync(server, "remove_integration", ("integrationId", "700000000000000001"));

        Assert.Contains("Deleted template **Starter** (code abc123)", template.Text, StringComparison.Ordinal);
        Assert.Contains("Removed integration 700000000000000001", integration.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_without_templates_says_so()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"T","icon":null,"splash":null,"discovery_splash":null,"owner_id":"555555555555555555","afk_timeout":300,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,"roles":[],"emojis":[],"features":[],"mfa_level":0,"system_channel_flags":0,"premium_tier":0,"preferred_locale":"en-US","nsfw_level":0,"premium_progress_bar_enabled":false,"stickers":[]}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", "[]")
            .On(HttpMethod.Get, "/users/555555555555555555", """{"id":"555555555555555555","username":"o","discriminator":"0","avatar":null}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/templates", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var templates = await CallAsync(server, "get_server", ("include", "templates"));

        Assert.Contains("Templates:\n - none", templates.Text, StringComparison.Ordinal);
    }

    private static readonly string WelcomeJson = $$"""
        {"guild_id":"1","enabled":true,"welcome_message":{"author_ids":["{{UserId}}"],"message":"Hello!"},
         "new_member_actions":[{"channel_id":"7","action_type":0,"title":"Say hi","description":"Introduce yourself"}],
         "resource_channels":[{"channel_id":"8","title":"Rules","description":"Read them"}]}
        """;

    [Fact]
    public async Task Get_server_shows_the_new_member_welcome_and_says_when_it_is_not_set_up()
    {
        var discord = WithGuild().On(HttpMethod.Get, $"/guilds/{GuildId}/new-member-welcome", WelcomeJson);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var (isError, text) = await CallAsync(server, "get_server", ("include", "new_member_welcome"));

        Assert.False(isError, text);
        Assert.Contains("New member welcome:", text, StringComparison.Ordinal);
        Assert.Contains("Message from 222222222222222222: Hello!", text, StringComparison.Ordinal);
        Assert.Contains("First action in channel 7: Say hi (Introduce yourself)", text, StringComparison.Ordinal);
        Assert.Contains("Resource channel 8: Rules (Read them)", text, StringComparison.Ordinal);

        var empty = WithGuild().On(HttpMethod.Get, $"/guilds/{GuildId}/new-member-welcome", string.Empty, HttpStatusCode.NoContent);
        await using var other = await TestMcpServer.StartAsync(empty, DefaultGuild);
        var (_, none) = await CallAsync(other, "get_server", ("include", "new_member_welcome"));
        Assert.Contains("not set up", none, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_server_lists_the_join_requests_with_the_status_asked_for()
    {
        var discord = WithGuild().On(HttpMethod.Get, $"/guilds/{GuildId}/requests", $$$"""
            {"total":3,"guild_join_requests":[{"id":"900","created_at":"2026-12-01T10:00:00+00:00","reviewed_at":null,"application_status":"SUBMITTED",
              "rejection_reason":null,"guild_id":"{{{GuildId}}}","user_id":"{{{UserId}}}","user":{"id":"{{{UserId}}}","username":"dana"}}]}
            """);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server", ("include", "join_requests"), ("joinRequestStatus", "approved"));

        Assert.False(isError, text);
        Assert.Contains("1 shown with status APPROVED (total 3)", text, StringComparison.Ordinal);
        Assert.Contains("Request 900 | dana (ID: 222222222222222222)", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/guilds/{GuildId}/requests?status=APPROVED&limit=25");
    }

    [Fact]
    public async Task Get_server_says_when_there_are_no_join_requests_and_refuses_an_unknown_status()
    {
        var discord = WithGuild().On(HttpMethod.Get, $"/guilds/{GuildId}/requests", """{"total":0,"guild_join_requests":[]}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, none) = await CallAsync(server, "get_server", ("include", "join_requests"));
        var (isError, text) = await CallAsync(server, "get_server", ("include", "join_requests"), ("joinRequestStatus", "maybe"));

        Assert.Contains("none with status SUBMITTED", none, StringComparison.Ordinal);
        Assert.True(isError);
        Assert.Contains("joinRequestStatus must be", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_server_pauses_invites_and_direct_messages_and_lifts_a_pause_with_an_empty_time()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Put, $"/guilds/{GuildId}/incident-actions", """{"invites_disabled_until":null,"dms_disabled_until":null}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server",
            ("incidentActions", new Dictionary<string, object?> { ["invitesDisabledUntil"] = "2027-01-15T18:00:00+02:00", ["dmsDisabledUntil"] = "" }));

        Assert.False(isError, text);
        Assert.Contains("incident actions", text, StringComparison.Ordinal);
        var body = JsonElement.Parse(discord.Requests.Single(r => r.Method == HttpMethod.Put).Body!);
        Assert.Equal("2027-01-15T16:00:00Z", body.GetProperty("invites_disabled_until").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("dms_disabled_until").ValueKind);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Theory]
    [InlineData("{}", "needs at least one of invitesDisabledUntil or dmsDisabledUntil")]
    [InlineData("""{"dmsDisabledUntil":"tomorrow"}""", "must be an ISO 8601 timestamp")]
    public async Task Edit_server_refuses_empty_or_unreadable_incident_actions(string json, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("incidentActions", JsonSerializer.Deserialize<Dictionary<string, object?>>(json)));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Review_join_request_approves_and_rejects_with_a_reason()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/requests/900", $$$"""
            {"id":"900","created_at":"2026-12-01T10:00:00+00:00","reviewed_at":"2026-12-02T10:00:00+00:00","application_status":"APPROVED","rejection_reason":null,
             "guild_id":"{{{GuildId}}}","user_id":"{{{UserId}}}","user":{"id":"{{{UserId}}}","username":"dana"}}
            """);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (approved, approvedText) = await CallAsync(server, "review_join_request", ("requestId", "900"), ("action", "approve"));
        var (rejected, rejectedText) = await CallAsync(server, "review_join_request", ("requestId", "900"), ("action", "reject"), ("rejectionReason", " Not today "));

        Assert.False(approved, approvedText);
        Assert.Equal("Approved join request 900 from dana.", approvedText);
        Assert.False(rejected, rejectedText);
        Assert.StartsWith("Rejected join request 900", rejectedText, StringComparison.Ordinal);
        var bodies = discord.Requests.Where(r => r.Method == HttpMethod.Patch).Select(r => JsonElement.Parse(r.Body!)).ToArray();
        Assert.Equal("APPROVED", bodies[0].GetProperty("action").GetString());
        Assert.False(bodies[0].TryGetProperty("rejection_reason", out _));
        Assert.Equal("REJECTED", bodies[1].GetProperty("action").GetString());
        Assert.Equal("Not today", bodies[1].GetProperty("rejection_reason").GetString());
    }

    [Theory]
    [InlineData("maybe", null, "action must be one of")]
    [InlineData("approve", "no", "only goes with action reject")]
    [InlineData("reject", "LONG", "at most 160 characters")]
    public async Task Review_join_request_refuses_bad_arguments(string action, string? reason, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "review_join_request", ("requestId", "900"), ("action", action), ("rejectionReason", reason == "LONG" ? new string('x', 161) : reason));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    private static readonly string TinyPng = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52]);

    [Fact]
    public async Task The_prune_estimate_can_count_members_whose_only_roles_are_given()
    {
        var discord = WithGuild().On(HttpMethod.Get, $"/guilds/{GuildId}/prune", """{"pruned":5}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_server", ("include", "prune_estimate"), ("pruneRoleIds", "555000000000000001, 555000000000000002"));

        Assert.False(isError, text);
        Assert.Contains("5 members inactive for 7 days or more and without roles or with only the roles 555000000000000001, 555000000000000002", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/guilds/{GuildId}/prune?days=7&include_roles=555000000000000001,555000000000000002");
    }

    [Fact]
    public async Task Edit_server_sends_pictures_as_data_uris_and_an_empty_one_removes_it()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"Test"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("icon", TinyPng), ("banner", TinyPng), ("splash", TinyPng), ("discoverySplash", TinyPng), ("homeHeader", TinyPng));
        var set = Body(discord, "PATCH");
        var removed = await CallAsync(server, "edit_server", ("icon", ""));
        var cleared = Body(discord, "PATCH");

        Assert.False(isError, text);
        foreach (var key in new[] { "icon", "banner", "splash", "discovery_splash", "home_header" })
        {
            Assert.StartsWith("data:image/png;base64,", set.GetProperty(key).GetString(), StringComparison.Ordinal);
        }

        Assert.False(removed.IsError, removed.Text);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("icon").ValueKind);
        Assert.Contains("server icon", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_picture_that_is_not_an_image_is_refused_and_nothing_is_sent()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("name", "New name"), ("banner", Convert.ToBase64String("plain text"u8.ToArray())));

        Assert.True(isError);
        Assert.Contains("banner", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("join_messages", 1)]
    [InlineData("join_messages, boost_messages", 3)]
    [InlineData("setup_tips,join_sticker_buttons,role_subscription_messages,role_subscription_sticker_buttons", 60)]
    [InlineData("", 0)]
    public async Task The_system_channel_messages_to_hide_become_discords_flag_bits(string names, int bits)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"Test"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("systemChannelFlags", names));

        Assert.False(isError, text);
        Assert.Equal(bits, Body(discord, "PATCH").GetProperty("system_channel_flags").GetInt32());
    }

    [Fact]
    public async Task An_unknown_system_channel_message_is_refused()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("systemChannelFlags", "join_messages, spam"));

        Assert.True(isError);
        Assert.Contains("systemChannelFlags", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("http://example.com/a.png", "icon")]
    [InlineData("https://localhost/a.png", "Could not download")]
    public async Task A_server_picture_address_must_be_a_public_https_one(string address, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("icon", address));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_picture_discord_leaves_out_of_its_answer_is_reported_as_not_applied()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}", $$"""{"id":"{{GuildId}}","name":"Test","icon":"abc","banner":null,"splash":"def"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_server", ("icon", TinyPng), ("banner", TinyPng), ("splash", TinyPng));
        var removed = await CallAsync(server, "edit_server", ("banner", ""));

        Assert.False(isError, text);
        Assert.Contains("Discord did not apply the server banner (needs the banner perk, boost level 2)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("discovery splash", text, StringComparison.Ordinal);
        Assert.DoesNotContain("invite splash:", text.Split("Discord did not apply")[1], StringComparison.Ordinal);
        Assert.DoesNotContain("Discord did not apply", removed.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_prune_names_both_permissions_it_needs(bool dryRun)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/prune", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden)
            .On(HttpMethod.Post, $"/guilds/{GuildId}/prune", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "prune_members", ("dryRun", dryRun));

        Assert.True(isError);
        Assert.Contains("This tool needs: Kick Members, Manage Server.", text, StringComparison.Ordinal);
    }
}
