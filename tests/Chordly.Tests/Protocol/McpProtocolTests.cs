using System.Net;
using Chordly.Tests.Support;
using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Protocol;

public class McpProtocolTests
{
    private const ulong ChannelId = 333333333333333333;

    private const ulong GuildId = 444444444444444444;

    private const ulong OwnerId = 555555555555555555;

    private static string Text(CallToolResult result)
        => string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private static Dictionary<string, object?> Args(params (string Key, object? Value)[] values)
        => values.ToDictionary(v => v.Key, v => v.Value);

    [Fact]
    public async Task Lists_tools_with_titles_annotations_and_instructions()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());

        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ExpectedTools.Names, tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, t => Assert.False(string.IsNullOrWhiteSpace(t.ProtocolTool.Title), $"{t.Name} has no title"));
        Assert.All(tools, t => Assert.NotNull(t.ProtocolTool.Annotations));

        var read = tools.Single(t => t.Name == "read_messages").ProtocolTool.Annotations;
        Assert.True(read?.ReadOnlyHint);
        Assert.True(read?.IdempotentHint);

        var send = tools.Single(t => t.Name == "send_message").ProtocolTool.Annotations;
        Assert.False(send?.ReadOnlyHint);
        Assert.False(send?.DestructiveHint);

        Assert.Contains("untrusted", server.Client.ServerInstructions, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Send_message_posts_content_and_returns_jump_link()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Post, $"/channels/{ChannelId}/messages", FakeDiscordHandler.MessageJson(999, ChannelId, "hello world"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}", $$"""{"id":"{{ChannelId}}","type":0,"guild_id":"{{GuildId}}","name":"general","position":0}""");
        await using var server = await TestMcpServer.StartAsync(discord);

        var result = await server.Client.CallToolAsync(
            "send_message", Args(("channelId", ChannelId.ToString()), ("content", "hello world")),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.Contains($"https://discord.com/channels/{GuildId}/{ChannelId}/999", Text(result));
        var post = Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post);
        Assert.Contains("hello world", post.Body);
    }

    [Fact]
    public async Task Send_message_rejects_overlong_content_before_calling_discord()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord);

        var result = await server.Client.CallToolAsync(
            "send_message", Args(("channelId", ChannelId.ToString()), ("content", new string('x', 2001))),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("2000", Text(result));
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Read_messages_returns_newest_first_and_honours_count()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages",
            $"[{FakeDiscordHandler.MessageJson(20, ChannelId, "second", "bob")},{FakeDiscordHandler.MessageJson(10, ChannelId, "first", "alice")}]");
        await using var server = await TestMcpServer.StartAsync(discord);

        var result = await server.Client.CallToolAsync(
            "read_messages", Args(("channelId", ChannelId.ToString()), ("count", 2)),
            cancellationToken: TestContext.Current.CancellationToken);

        var text = Text(result);
        Assert.NotEqual(true, result.IsError);
        Assert.Contains("Retrieved 2 messages", text);
        Assert.True(text.IndexOf("second", StringComparison.Ordinal) < text.IndexOf("first", StringComparison.Ordinal));
        Assert.Contains("limit=2", Assert.Single(discord.Requests, r => r.PathAndQuery.Contains("/messages", StringComparison.Ordinal)).PathAndQuery);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Read_messages_validates_count(int count)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());

        var result = await server.Client.CallToolAsync(
            "read_messages", Args(("channelId", ChannelId.ToString()), ("count", count)),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("between 1 and 100", Text(result));
    }

    [Fact]
    public async Task Read_messages_rejects_multiple_cursors()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());

        var result = await server.Client.CallToolAsync(
            "read_messages", Args(("channelId", ChannelId.ToString()), ("before", "5"), ("after", "6")),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("mutually exclusive", Text(result));
    }

    [Fact]
    public async Task Discord_permission_errors_become_actionable_tool_errors()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages",
            """{"code":50013,"message":"Missing Permissions"}""", HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord);

        var result = await server.Client.CallToolAsync(
            "read_messages", Args(("channelId", ChannelId.ToString())),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("50013", Text(result));
        Assert.Contains("permission", Text(result), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Invalid_channel_id_is_reported_without_calling_discord()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord);

        var result = await server.Client.CallToolAsync(
            "send_message", Args(("channelId", "general"), ("content", "hi")),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("channelId", Text(result));
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Get_server_uses_default_guild_when_omitted()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}", $$"""
                {"id":"{{GuildId}}","name":"Test Guild","icon":null,"splash":null,"discovery_splash":null,"owner_id":"{{OwnerId}}",
                 "afk_channel_id":null,"afk_timeout":300,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,
                 "roles":[],"emojis":[],"features":[],"mfa_level":0,"application_id":null,"system_channel_id":null,"system_channel_flags":0,
                 "rules_channel_id":null,"vanity_url_code":null,"description":null,"banner":null,"premium_tier":2,"premium_subscription_count":7,
                 "preferred_locale":"en-US","public_updates_channel_id":null,"nsfw_level":0,"premium_progress_bar_enabled":false,"stickers":[],
                 "approximate_member_count":42,"safety_alerts_channel_id":null}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $$"""
                [{"id":"1","type":0,"guild_id":"{{GuildId}}","name":"general","position":0},
                 {"id":"2","type":0,"guild_id":"{{GuildId}}","name":"random","position":1},
                 {"id":"3","type":2,"guild_id":"{{GuildId}}","name":"voice","position":2},
                 {"id":"4","type":4,"guild_id":"{{GuildId}}","name":"cat","position":3}]
                """)
            .On(HttpMethod.Get, $"/users/{OwnerId}", $$"""{"id":"{{OwnerId}}","username":"theowner","discriminator":"0","avatar":null}""");
        await using var server = await TestMcpServer.StartAsync(discord, defaultGuildId: GuildId.ToString());

        var result = await server.Client.CallToolAsync("get_server", cancellationToken: TestContext.Current.CancellationToken);

        var text = Text(result);
        Assert.NotEqual(true, result.IsError);
        Assert.Contains("Server Name: Test Guild", text);
        Assert.Contains("Owner: theowner", text);
        Assert.Contains("Members: 42", text);
        Assert.Contains("- Text: 2", text);
        Assert.Contains("- Voice: 1", text);
        Assert.Contains("- Categories: 1", text);
        Assert.Contains("Count: 7", text);
    }

    [Fact]
    public async Task Get_server_without_any_guild_explains_how_to_fix_it()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());

        var result = await server.Client.CallToolAsync("get_server", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("CHORDLY_DISCORD_GUILD_ID", Text(result));
    }
}
