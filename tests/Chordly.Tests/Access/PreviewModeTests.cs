using System.Text.Json;
using Chordly.Tests.Support;
using ModelContextProtocol.Client;

namespace Chordly.Tests.Access;

/// <summary>Preview mode across every tool that writes: the call reaches its first change, reports it and sends nothing (R-117).</summary>
public class PreviewModeTests
{
    private const string Guild = "444444444444444444";

    private const string Text = "10";

    private const string Voice = "11";

    private const string Stage = "12";

    private const string Thread = "13";

    private const string News = "14";

    private const string Message = "20";

    private const string User = "30";

    private const string Role = "40";

    private const string Hook = "50";

    /// <summary>One call of every writing tool, with arguments that pass its checks.</summary>
    private static readonly Dictionary<string, (string Key, object? Value)[]> Calls = new(StringComparer.Ordinal)
    {
        ["add_reaction"] = [("channelId", Text), ("messageId", Message), ("emoji", "👍")],
        ["add_thread_member"] = [("threadId", Thread), ("userId", User)],
        ["ban_member"] = [("userId", User)],
        ["consume_entitlement"] = [("entitlementId", "60")],
        ["create_invite"] = [("channelId", Text)],
        ["create_thread"] = [("channelId", Text), ("name", "plans")],
        ["delete_automod_rule"] = [("ruleId", "70")],
        ["delete_channel"] = [("channelId", Text)],
        ["delete_event"] = [("eventId", "80")],
        ["delete_event_exception"] = [("eventId", "80"), ("exceptionId", "81")],
        ["delete_expression"] = [("id", "90")],
        ["delete_invite"] = [("inviteCode", "abc")],
        ["delete_message"] = [("channelId", Text), ("messageId", Message)],
        ["delete_role"] = [("roleId", Role)],
        ["delete_template"] = [("code", "tpl")],
        ["delete_webhook"] = [("webhookId", Hook)],
        ["edit_bot_identity"] = [("nickname", "Helper")],
        ["edit_invite_targets"] = [("inviteCode", "abc"), ("addUserIds", User)],
        ["edit_member"] = [("userId", User), ("nickname", "Sam")],
        ["edit_message"] = [("channelId", Text), ("messageId", Message), ("content", "new")],
        ["edit_server"] = [("name", "New name")],
        ["edit_voice_state"] = [("channelId", Stage), ("suppress", false), ("userId", User)],
        ["end_poll"] = [("channelId", Text), ("messageId", Message)],
        ["end_stage_instance"] = [("channelId", Stage)],
        ["follow_announcement_channel"] = [("channelId", News), ("targetChannelId", Text)],
        ["kick_member"] = [("userId", User)],
        ["leave_server"] = [("guildId", Guild)],
        ["pin_message"] = [("channelId", Text), ("messageId", Message), ("pinned", true)],
        ["prune_members"] = [("days", 30), ("dryRun", false)],
        ["publish_message"] = [("channelId", News), ("messageId", Message)],
        ["remove_channel_permissions"] = [("channelId", Text), ("targetType", "role"), ("targetId", Role)],
        ["remove_integration"] = [("integrationId", "95")],
        ["remove_reaction"] = [("channelId", Text), ("messageId", Message), ("emoji", "👍"), ("scope", "own")],
        ["remove_thread_member"] = [("threadId", Thread), ("userId", User)],
        ["reorder_channels"] = [("moves", new[] { new { channelId = Text, position = 1 } })],
        ["reorder_roles"] = [("moves", new[] { new { roleId = Role, position = 1 } })],
        ["review_join_request"] = [("requestId", "96"), ("action", "approve")],
        ["save_automod_rule"] = [("name", "links"), ("triggerType", "keyword"), ("keywords", new[] { "spam" }), ("blockMessage", true)],
        ["save_channel"] = [("name", "plans"), ("type", "text")],
        ["save_event"] = [("name", "Meet"), ("scheduledStartTime", "2099-01-15T18:00:00Z"), ("scheduledEndTime", "2099-01-15T19:00:00Z"), ("entityType", "external"), ("location", "Park")],
        ["save_event_exception"] = [("eventId", "80"), ("originalStartTime", "2099-01-15T18:00:00Z"), ("canceled", true)],
        ["save_expression"] = [("name", "wave"), ("image", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")],
        ["save_role"] = [("name", "Helpers")],
        ["save_template"] = [("name", "base")],
        ["save_webhook"] = [("channelId", Text), ("name", "news")],
        ["send_message"] = [("channelId", Text), ("content", "hello")],
        ["send_webhook_message"] = [("webhookUrl", $"https://discord.com/api/webhooks/{Hook}00000000000000000/{FakeDiscordHandler.WebhookToken}"), ("message", "hello")],
        ["set_channel_permissions"] = [("channelId", Text), ("targetType", "role"), ("targetId", Role), ("denyPermissions", "Send Messages")],
        ["set_stage_instance"] = [("channelId", Stage), ("topic", "Q and A")],
        ["unban_member"] = [("userId", User)],
    };

    public static TheoryData<string> Tools() => [.. Calls.Keys.Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Every_writing_tool_has_a_call_here()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());
        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        var writing = tools.Where(t => t.ProtocolTool.Annotations?.ReadOnlyHint != true).Select(t => t.Name);

        Assert.Equal(writing.Order(StringComparer.Ordinal), Calls.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Tools))]
    public async Task A_writing_tool_reports_its_change_and_sends_none(string tool)
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord, Guild, configure: o => o.Preview = true);

        var (isError, text) = await McpTestHelpers.CallAsync(server, tool, Calls[tool]);

        Assert.True(isError, text);
        Assert.Contains("nothing was changed", text, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.WebhookToken, text, StringComparison.Ordinal);
        Assert.All(discord.Requests, r => Assert.True(r.Method == HttpMethod.Get, $"{r.Method} {r.PathAndQuery} was sent"));
    }

    [Theory]
    [InlineData("send_message")]
    [InlineData("read_messages")]
    public async Task A_direct_message_is_opened_so_it_can_be_read_or_described(string tool)
    {
        var discord = Discord()
            .On(HttpMethod.Post, "/users/@me/channels", FakeDiscordHandler.DmChannelJson(15, 30))
            .On(HttpMethod.Get, "/channels/15/messages", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, Guild, configure: o => o.Preview = true);
        (string, object?)[] args = tool == "send_message" ? [("userId", User), ("content", "hello")] : [("userId", User)];

        var (isError, text) = await McpTestHelpers.CallAsync(server, tool, args);

        Assert.Equal(tool == "send_message", isError);
        Assert.Equal(isError, text.Contains("POST channels/15/messages", StringComparison.Ordinal));
        Assert.All(discord.Requests, r => Assert.True(r.Method == HttpMethod.Get || r.PathAndQuery == "/users/@me/channels", $"{r.Method} {r.PathAndQuery} was sent"));
    }

    [Fact]
    public async Task A_call_the_limits_refuse_is_refused_and_not_previewed()
    {
        await using var server = await TestMcpServer.StartAsync(Discord(), configure: o =>
        {
            o.Preview = true;
            o.AllowedGuildIds = "100";
        });

        var (isError, text) = await McpTestHelpers.CallAsync(server, "leave_server", ("guildId", Guild));

        Assert.True(isError);
        Assert.Contains("CHORDLY_ALLOWED_GUILD_IDS", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Preview mode", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("create_invite", "channelId", Text, "targetUserIds")]
    [InlineData("edit_invite_targets", "inviteCode", "abc", "replaceUserIds")]
    public async Task A_list_of_invited_users_is_shown(string tool, string key, string value, string users)
    {
        await using var server = await TestMcpServer.StartAsync(Discord(), Guild, configure: o => o.Preview = true);

        var (isError, text) = await McpTestHelpers.CallAsync(server, tool, (key, value), (users, "123456789012345678,223456789012345678"));

        Assert.True(isError, text);
        Assert.Contains("target_users_file: ", text, StringComparison.Ordinal);
        Assert.Contains("123456789012345678\r\n223456789012345678", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sticker_shows_its_fields_and_the_size_of_its_picture()
    {
        await using var server = await TestMcpServer.StartAsync(Discord(), Guild, configure: o => o.Preview = true);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "save_expression", [("kind", "sticker"), ("name", "wave"), ("tags", "hi"), .. Calls["save_expression"].Where(a => a.Key == "image")]);

        Assert.True(isError, text);
        Assert.Contains("name: wave", text, StringComparison.Ordinal);
        Assert.Matches(@"file: file \S+ \(\d+ bytes\)", text);
    }

    /// <summary>A Discord that answers the reads the tools make before they write.</summary>
    private static FakeDiscordHandler Discord()
    {
        var guild = FakeDiscordHandler.GuildIdValue;
        var get = HttpMethod.Get;
        return new FakeDiscordHandler()
            .On(get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"bot","discriminator":"0","avatar":null,"bot":true}""")
            .On(get, $"/channels/{Text}", FakeDiscordHandler.ChannelJson(10, 0, guild, "general")
                .Replace("\"permission_overwrites\":[]", $"\"permission_overwrites\":[{{\"id\":\"{Role}\",\"type\":0,\"allow\":\"0\",\"deny\":\"0\"}}]", StringComparison.Ordinal))
            .On(get, $"/guilds/{Guild}", $$"""
                {"id":"{{Guild}}","name":"Test Server","icon":null,"splash":null,"discovery_splash":null,"owner_id":"555555555555555555","afk_channel_id":null,
                 "afk_timeout":300,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,"roles":[],"emojis":[],"features":[],
                 "mfa_level":0,"application_id":null,"system_channel_id":null,"system_channel_flags":0,"rules_channel_id":null,"vanity_url_code":null,
                 "description":null,"banner":null,"premium_tier":0,"premium_subscription_count":0,"preferred_locale":"en-US","public_updates_channel_id":null,
                 "nsfw_level":0,"premium_progress_bar_enabled":false,"stickers":[],"safety_alerts_channel_id":null}
                """)
            .On(get, $"/guilds/{Guild}/scheduled-events/80", FakeDiscordHandler.EventJson(80, "Meet"))
            .On(get, $"/guilds/{Guild}/emojis/90", FakeDiscordHandler.EmojiJson(90, "wave"))
            .On(get, $"/guilds/{Guild}/auto-moderation/rules/70", $$$"""
                {"id":"70","guild_id":"{{{Guild}}}","name":"links","creator_id":"222222222222222222","event_type":1,"trigger_type":1,
                 "trigger_metadata":{"keyword_filter":["spam"],"regex_patterns":[],"presets":[],"allow_list":[],"mention_total_limit":null},
                 "actions":[{"type":1,"metadata":{}}],"enabled":true,"exempt_roles":[],"exempt_channels":[]}
                """)
            .On(get, "/invites/abc", FakeDiscordHandler.InviteJson("abc", 10))
            .On(get, $"/channels/{Voice}", FakeDiscordHandler.ChannelJson(11, 2, guild, "voice"))
            .On(get, $"/channels/{Stage}", FakeDiscordHandler.ChannelJson(12, 13, guild, "stage"))
            .On(get, $"/channels/{Thread}", FakeDiscordHandler.ThreadJson(13, 10, "topic"))
            .On(get, $"/channels/{News}", FakeDiscordHandler.ChannelJson(14, 5, guild, "news"))
            .On(get, $"/guilds/{Guild}/channels", $"[{FakeDiscordHandler.ChannelJson(10, 0, guild, "general")}]")
            .On(get, $"/guilds/{Guild}/roles", $"[{FakeDiscordHandler.RoleJson(guild, "@everyone", position: 0)},{FakeDiscordHandler.RoleJson(40, "Helpers")}]")
            .On(get, $"/channels/{Text}/messages/{Message}", FakeDiscordHandler.MessageJson(20, 10, "hi", authorId: FakeDiscordHandler.BotId))
            .On(get, $"/channels/{News}/messages/{Message}", FakeDiscordHandler.MessageJson(20, 14, "hi", authorId: FakeDiscordHandler.BotId))
            .On(get, $"/guilds/{Guild}/members/{User}", FakeDiscordHandler.MemberJson(30, "sam"))
            .On(get, $"/guilds/{Guild}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot", roles: $"\"{Role}\""))
            .On(get, $"/webhooks/{Hook}", FakeDiscordHandler.WebhookJson(50, 10, "news"));
    }
}
