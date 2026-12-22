using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Webhooks;

/// <summary>The webhook tools.</summary>
public class WebhookToolsTests
{
    private const ulong WebhookId = 900000000000000001;

    private static readonly string DefaultGuild = GuildId.ToString();

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    private static string TextChannel() => FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general");

    [Fact]
    public async Task Creating_a_webhook_returns_the_full_url_once()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Post, $"/channels/{ChannelId}/webhooks", FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "alerts"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_webhook", ("channelId", ChannelId.ToString()), ("name", "alerts"));

        Assert.False(isError, text);
        Assert.Contains($"https://discord.com/api/webhooks/{WebhookId}/{FakeDiscordHandler.WebhookToken}", text, StringComparison.Ordinal);
        Assert.Equal("alerts", Body(discord, "POST").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Creating_a_webhook_rejects_a_name_over_80_characters()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_webhook", ("channelId", ChannelId.ToString()), ("name", new string('w', 81)));

        Assert.True(isError);
        Assert.Contains("at most 80", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Get_webhooks_never_shows_the_token()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Get, $"/channels/{ChannelId}/webhooks", $"[{FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "alerts")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_webhooks", ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"(ID: {WebhookId}) **[alerts]**", text, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.WebhookToken, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_webhooks_says_so_when_there_are_none()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Get, $"/channels/{ChannelId}/webhooks", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_webhooks", ("channelId", ChannelId.ToString()));

        Assert.Equal("No webhooks found", text);
    }

    [Fact]
    public async Task Delete_webhook_names_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/webhooks/{WebhookId}", FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "alerts"))
            .On(HttpMethod.Delete, $"/webhooks/{WebhookId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_webhook", ("webhookId", WebhookId.ToString()));

        Assert.False(isError, text);
        Assert.Equal("Deleted alerts webhook", text);
    }

    [Fact]
    public async Task Delete_webhook_from_another_server_is_refused()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/webhooks/{WebhookId}", FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "alerts", guildId: 999999999999999999));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_webhook", ("webhookId", WebhookId.ToString()));

        Assert.True(isError);
        Assert.Contains("was not found in server", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Send_webhook_message_posts_with_the_token_in_the_path()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/webhooks/{WebhookId}/{FakeDiscordHandler.WebhookToken}", FakeDiscordHandler.MessageJson(999, ChannelId, "hi"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "send_webhook_message", ("webhookUrl", $"https://discord.com/api/webhooks/{WebhookId}/{FakeDiscordHandler.WebhookToken}"), ("message", "hi"));

        Assert.False(isError, text);
        Assert.Contains($"Message ID: 999 in channel {ChannelId}", text, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.WebhookToken, text, StringComparison.Ordinal);
        Assert.Contains("wait=", discord.Requests.Last().PathAndQuery, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("http://discord.com/api/webhooks/900000000000000001/abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("https://evil.example/api/webhooks/900000000000000001/abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("https://discord.com.evil.example/api/webhooks/900000000000000001/abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("https://discord.com/api/webhooks/not-an-id/abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("https://discord.com/somewhere/else")]
    [InlineData("ftp://discord.com/api/webhooks/900000000000000001/abcdefghijklmnopqrstuvwxyz0123456789")]
    public async Task Send_webhook_message_refuses_anything_that_is_not_a_discord_webhook_url(string url)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "send_webhook_message", ("webhookUrl", url), ("message", "hi"));

        Assert.True(isError);
        Assert.Contains("webhookUrl must look like", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Get_webhooks_without_a_channel_lists_the_whole_server_and_one_can_be_shown_by_id()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/webhooks", $"[{FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "alerts")},{FakeDiscordHandler.WebhookJson(WebhookId + 1, ChannelId, "logs")}]")
            .On(HttpMethod.Get, $"/webhooks/{WebhookId}", FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "alerts"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var all = await CallAsync(server, "get_webhooks");
        var one = await CallAsync(server, "get_webhooks", ("webhookId", WebhookId.ToString()));
        var both = await CallAsync(server, "get_webhooks", ("webhookId", WebhookId.ToString()), ("channelId", ChannelId.ToString()));

        Assert.Contains("Retrieved 2 webhooks", all.Text, StringComparison.Ordinal);
        Assert.Contains($"Channel: {ChannelId}", all.Text, StringComparison.Ordinal);
        Assert.Contains("Retrieved 1 webhooks", one.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.WebhookToken, all.Text + one.Text, StringComparison.Ordinal);
        Assert.True(both.IsError);
        Assert.Contains("not both", both.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Editing_a_webhook_renames_it_and_moves_it_without_showing_the_token()
    {
        var other = ChannelId + 1;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/webhooks/{WebhookId}", FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "alerts"))
            .On(HttpMethod.Get, $"/channels/{other}", FakeDiscordHandler.ChannelJson(other, 0, GuildId, "other"))
            .On(HttpMethod.Patch, $"/webhooks/{WebhookId}", FakeDiscordHandler.WebhookJson(WebhookId, other, "renamed"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_webhook", ("webhookId", WebhookId.ToString()), ("name", "renamed"), ("channelId", other.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Updated renamed webhook", text, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeDiscordHandler.WebhookToken, text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.Equal("renamed", body.GetProperty("name").GetString());
        Assert.Equal(other.ToString(), body.GetProperty("channel_id").ToString());
    }

    [Theory]
    [InlineData(null, "alerts", "channelId is required")]
    [InlineData("webhook", null, "Nothing to change")]
    public async Task Saving_a_webhook_checks_what_it_needs(string? webhookId, string? name, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_webhook", ("webhookId", webhookId is null ? null : WebhookId.ToString()), ("name", name));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_webhook_id_too_large_for_a_snowflake_gets_a_clear_error()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());

        var (isError, text) = await CallAsync(
            server, "send_webhook_message", ("webhookUrl", $"https://discord.com/api/webhooks/99999999999999999999/{FakeDiscordHandler.WebhookToken}"), ("message", "hi"));

        Assert.True(isError);
        Assert.Contains("webhookUrl must look like", text, StringComparison.Ordinal);
    }

    // ---- webhook messages: name, picture, embed, poll, flags and threads

    private static string HookUrl => $"https://discord.com/api/webhooks/{WebhookId}/{FakeDiscordHandler.WebhookToken}";

    private static FakeDiscordHandler HookThatAnswers()
        => new FakeDiscordHandler().On(HttpMethod.Post, $"/webhooks/{WebhookId}/{FakeDiscordHandler.WebhookToken}", FakeDiscordHandler.MessageJson(999, ChannelId, "hi"));

    [Fact]
    public async Task A_webhook_message_can_carry_a_name_a_picture_an_embed_a_poll_and_flags()
    {
        var discord = HookThatAnswers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "send_webhook_message", ("webhookUrl", HookUrl), ("username", " TestBot "), ("avatarUrl", "https://example.com/a.png"),
            ("embed", new Dictionary<string, object?> { ["title"] = "Release" }),
            ("poll", new Dictionary<string, object?> { ["question"] = "Lunch?", ["answers"] = new[] { "Pizza", "Soup" } }),
            ("suppressEmbeds", true), ("silent", true));

        Assert.False(isError, text);
        using var body = JsonDocument.Parse(discord.Requests.Last(r => r.Method == HttpMethod.Post).Body!);
        var root = body.RootElement;
        Assert.Equal("TestBot", root.GetProperty("username").GetString());
        Assert.Equal("https://example.com/a.png", root.GetProperty("avatar_url").GetString());
        Assert.Equal("Release", root.GetProperty("embeds")[0].GetProperty("title").GetString());
        Assert.Equal("Lunch?", root.GetProperty("poll").GetProperty("question").GetProperty("text").GetString());
        Assert.Equal((1 << 2) | (1 << 12), root.GetProperty("flags").GetInt32());
    }

    [Fact]
    public async Task A_webhook_message_with_only_an_embed_is_allowed_and_an_empty_one_is_not()
    {
        var discord = HookThatAnswers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var ok = await CallAsync(server, "send_webhook_message", ("webhookUrl", HookUrl), ("embed", new Dictionary<string, object?> { ["title"] = "x" }));
        var empty = await CallAsync(server, "send_webhook_message", ("webhookUrl", HookUrl));

        Assert.False(ok.IsError, ok.Text);
        Assert.True(empty.IsError);
        Assert.Contains("message, an embed or a poll", empty.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_webhook_message_goes_into_a_thread_by_id()
    {
        var discord = HookThatAnswers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "send_webhook_message", ("webhookUrl", HookUrl), ("message", "hi"), ("threadId", "555000000000000044"));

        Assert.False(isError, text);
        Assert.Contains("thread_id=555000000000000044", discord.Requests.Last(r => r.Method == HttpMethod.Post).PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_webhook_can_start_a_forum_post_with_tags()
    {
        var discord = HookThatAnswers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "send_webhook_message", ("webhookUrl", HookUrl), ("message", "hi"), ("threadName", " Release notes "), ("appliedTagIds", FakeDiscordHandler.BugTag.ToString()));

        Assert.False(isError, text);
        using var body = JsonDocument.Parse(discord.Requests.Last(r => r.Method == HttpMethod.Post).Body!);
        Assert.Equal("Release notes", body.RootElement.GetProperty("thread_name").GetString());
        Assert.Equal(FakeDiscordHandler.BugTag, body.RootElement.GetProperty("applied_tags")[0].GetUInt64());
    }

    [Theory]
    [InlineData("threadId", "555000000000000044", "threadName", "x", "not both")]
    [InlineData("appliedTagIds", "888000000000000001", "username", "x", "only goes with threadName")]
    [InlineData("avatarUrl", "http://example.com/a.png", "username", "x", "https")]
    public async Task Webhook_message_options_that_do_not_fit_together_are_refused_before_sending(string a, string av, string b, string bv, string message)
    {
        var discord = HookThatAnswers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "send_webhook_message", ("webhookUrl", HookUrl), ("message", "hi"), (a, av), (b, bv));

        Assert.True(isError);
        Assert.Contains(message, text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task A_webhook_username_longer_than_eighty_characters_is_refused()
    {
        var discord = HookThatAnswers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "send_webhook_message", ("webhookUrl", HookUrl), ("message", "hi"), ("username", new string('a', 81)));

        Assert.True(isError);
        Assert.Contains("at most 80", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    // ---- webhook picture

    private static readonly string TinyPng = Convert.ToBase64String(
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
    ]);

    [Fact]
    public async Task A_webhook_picture_is_sent_as_a_data_uri_and_an_empty_one_removes_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/webhooks/{WebhookId}", FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "hook"))
            .On(HttpMethod.Patch, $"/webhooks/{WebhookId}", FakeDiscordHandler.WebhookJson(WebhookId, ChannelId, "hook"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var set = await CallAsync(server, "save_webhook", ("webhookId", WebhookId.ToString()), ("avatar", TinyPng));
        using var withPicture = JsonDocument.Parse(discord.Requests.Last(r => r.Method == HttpMethod.Patch).Body!);
        var removed = await CallAsync(server, "save_webhook", ("webhookId", WebhookId.ToString()), ("avatar", ""));
        using var without = JsonDocument.Parse(discord.Requests.Last(r => r.Method == HttpMethod.Patch).Body!);

        Assert.False(set.IsError, set.Text);
        Assert.StartsWith("data:image/png;base64,", withPicture.RootElement.GetProperty("avatar").GetString(), StringComparison.Ordinal);
        Assert.False(removed.IsError, removed.Text);
        Assert.Equal(JsonValueKind.Null, without.RootElement.GetProperty("avatar").ValueKind);
    }

    [Fact]
    public async Task A_picture_that_is_not_an_image_is_refused_by_name()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_webhook", ("webhookId", WebhookId.ToString()), ("avatar", Convert.ToBase64String("not an image at all"u8.ToArray())));

        Assert.True(isError);
        Assert.Contains("avatar", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }
}
