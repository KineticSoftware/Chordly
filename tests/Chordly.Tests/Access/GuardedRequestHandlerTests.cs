using System.Net;
using Chordly.Hosting.Settings;
using Chordly.Tests.Support;
using ModelContextProtocol;

namespace Chordly.Tests.Access;

/// <summary>What the guard lets through to Discord (R-115, R-116), for the tools and for every operation they cover.</summary>
public class GuardedRequestHandlerTests
{
    private const string Mine = "100";

    private const string Theirs = "200";

    private const string Friend = "300";

    /// <summary>A Discord where channel 5 is in the allowed server, channel 6 in another and channel 7 is a direct message.</summary>
    private static FakeDiscordHandler Discord() => new FakeDiscordHandler()
        .On(HttpMethod.Get, "/channels/5", $$"""{"id":"5","type":0,"guild_id":"{{Mine}}","name":"mine"}""")
        .On(HttpMethod.Get, "/channels/6", $$"""{"id":"6","type":0,"guild_id":"{{Theirs}}","name":"theirs"}""")
        .On(HttpMethod.Get, "/channels/7", $$"""{"id":"7","type":1,"recipients":[{"id":"{{Friend}}","username":"friend"}]}""");

    private static Task<TestMcpServer> ServerAsync(FakeDiscordHandler discord, string? direct = null)
        => TestMcpServer.StartAsync(discord, configure: o =>
        {
            o.AllowedGuildIds = Mine;
            o.DirectMessages = direct;
        });

    private static IEnumerable<string> Sent(FakeDiscordHandler discord) => discord.Requests.Select(r => $"{r.Method.Method} {r.PathAndQuery}");

    private static void NothingChanged(FakeDiscordHandler discord) => Assert.All(discord.Requests, r => Assert.True(r.Method == HttpMethod.Get, $"{r.Method} {r.PathAndQuery} was sent"));

    [Fact]
    public async Task A_call_naming_another_server_sends_nothing()
    {
        var discord = Discord();
        await using var server = await ServerAsync(discord);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "list_channels", ("guildId", Theirs));

        Assert.True(isError);
        Assert.Contains("CHORDLY_ALLOWED_GUILD_IDS", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_channel_of_another_server_is_looked_up_once_and_refused()
    {
        var discord = Discord();
        await using var server = await ServerAsync(discord);

        var first = await McpTestHelpers.CallAsync(server, "send_message", ("channelId", "6"), ("content", "hi"));
        var second = await McpTestHelpers.CallAsync(server, "send_message", ("channelId", "6"), ("content", "hi again"));

        Assert.True(first.IsError);
        Assert.True(second.IsError);
        Assert.Contains("CHORDLY_ALLOWED_GUILD_IDS", second.Text, StringComparison.Ordinal);
        Assert.Equal("GET /channels/6", Assert.Single(Sent(discord)));
    }

    [Fact]
    public async Task A_channel_of_an_allowed_server_works()
    {
        var discord = Discord().On(HttpMethod.Get, "/channels/5/messages", "[]");
        await using var server = await ServerAsync(discord);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "read_messages", ("channelId", "5"));

        Assert.False(isError, text);
        Assert.Contains(discord.Requests, r => r.PathAndQuery.StartsWith("/channels/5/messages", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("userId", Friend)]
    [InlineData("channelId", "7")]
    public async Task With_a_server_list_direct_messages_are_refused_by_user_and_by_channel(string key, string value)
    {
        var discord = Discord();
        await using var server = await ServerAsync(discord);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "send_message", (key, value), ("content", "hi"));

        Assert.True(isError);
        Assert.Contains("CHORDLY_DIRECT_MESSAGES", text, StringComparison.Ordinal);
        NothingChanged(discord);
    }

    [Fact]
    public async Task A_listed_user_can_be_messaged_and_another_cannot()
    {
        var discord = Discord()
            .On(HttpMethod.Post, "/users/@me/channels", $$"""{"id":"7","type":1,"recipients":[{"id":"{{Friend}}","username":"friend"}]}""")
            .On(HttpMethod.Post, "/channels/7/messages", """{"id":"9","channel_id":"7","content":"hi","author":{"id":"1","username":"bot"},"timestamp":"2026-01-01T00:00:00+00:00","type":0,"mentions":[],"mention_roles":[],"attachments":[],"embeds":[]}""");
        await using var server = await ServerAsync(discord, direct: Friend);

        var allowed = await McpTestHelpers.CallAsync(server, "send_message", ("userId", Friend), ("content", "hi"));
        var refused = await McpTestHelpers.CallAsync(server, "send_message", ("userId", "301"), ("content", "hi"));

        Assert.False(allowed.IsError, allowed.Text);
        Assert.True(refused.IsError);
        Assert.Single(discord.Requests, r => r.PathAndQuery == "/users/@me/channels");
    }

    [Fact]
    public async Task A_webhook_of_another_server_is_refused()
    {
        var discord = Discord().On(HttpMethod.Get, "/webhooks/8/tok", $$"""{"id":"8","type":1,"guild_id":"{{Theirs}}","channel_id":"6"}""");
        await using var server = await ServerAsync(discord);

        var (isError, _) = await McpTestHelpers.CallAsync(server, "send_webhook_message", ("webhookUrl", "https://discord.com/api/webhooks/8/tok"), ("message", "hi"));

        Assert.True(isError);
        NothingChanged(discord);
    }

    [Fact]
    public async Task An_invite_to_another_server_is_not_deleted()
    {
        var discord = Discord().On(HttpMethod.Get, "/invites/abc", $$$"""{"code":"abc","guild":{"id":"{{{Theirs}}}","name":"theirs"}}""");
        await using var server = await ServerAsync(discord);

        var (isError, _) = await McpTestHelpers.CallAsync(server, "delete_invite", ("inviteCode", "abc"), ("guildId", Mine));

        Assert.True(isError);
        NothingChanged(discord);
    }

    [Fact]
    public async Task Following_a_channel_into_another_server_is_refused()
    {
        var discord = Discord();
        await using var server = await ServerAsync(discord);

        var (isError, _) = await McpTestHelpers.CallAsync(server, "follow_announcement_channel", ("channelId", "5"), ("targetChannelId", "6"), ("guildId", Mine));

        Assert.True(isError);
        NothingChanged(discord);
    }

    [Fact]
    public async Task A_look_up_that_fails_shows_what_Discord_said_and_sends_nothing_else()
    {
        var discord = Discord().On(HttpMethod.Get, "/channels/404", """{"code":10003,"message":"Unknown Channel"}""", HttpStatusCode.NotFound);
        await using var server = await ServerAsync(discord);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "send_message", ("channelId", "404"), ("content", "hi"));

        Assert.True(isError);
        Assert.Contains("Unknown Channel", text, StringComparison.Ordinal);
        Assert.Equal("GET /channels/404", Assert.Single(Sent(discord)));
    }

    [Fact]
    public async Task The_answer_to_a_slash_command_is_not_held_up()
    {
        var inner = new FakeDiscordHandler().On(HttpMethod.Patch, "/webhooks/42/abc/messages/@original", "{}");
        using var guard = Guard(inner);
        using var request = new HttpRequestMessage(HttpMethod.Patch, "https://discord.com/api/v10/webhooks/42/abc/messages/@original");

        using var response = await guard.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.True(response.IsSuccessStatusCode);
        Assert.Single(inner.Requests);
    }

    [Fact]
    public async Task Without_limits_nothing_is_looked_up()
    {
        var discord = Discord().On(HttpMethod.Get, "/channels/6/messages", "[]");
        await using var server = await TestMcpServer.StartAsync(discord);

        await McpTestHelpers.CallAsync(server, "read_messages", ("channelId", "6"));

        Assert.DoesNotContain(discord.Requests, r => r.PathAndQuery == "/channels/6");
    }

    [Fact]
    public async Task Every_operation_a_tool_covers_is_held_to_the_server_list()
    {
        // Operations that belong to no server: the bot and its application, and public lists. A new one has to be added here on purpose.
        string[] botWide =
        [
            "DELETE /applications/{application_id}/emojis/{emoji_id}",
            "GET /applications/@me",
            "GET /applications/{application_id}/emojis",
            "GET /applications/{application_id}/emojis/{emoji_id}",
            "GET /oauth2/applications/@me",
            "GET /skus/{sku_id}/subscriptions",
            "GET /skus/{sku_id}/subscriptions/{subscription_id}",
            "GET /soundboard-default-sounds",
            "GET /sticker-packs",
            "GET /stickers/{sticker_id}",
            "GET /users/@me",
            "GET /users/@me/guilds",
            "GET /users/{user_id}",
            "PATCH /applications/{application_id}/emojis/{emoji_id}",
            "PATCH /webhooks/{webhook_id}/{webhook_token}/messages/@original",
            "POST /applications/{application_id}/emojis",
        ];

        var covered = File.ReadAllLines(RepoRoot.File("docs", "API-COVERAGE.md"))
            .Where(l => l.StartsWith("| ", StringComparison.Ordinal))
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .Where(c => c.Length > 3 && c[1].Contains(" `/", StringComparison.Ordinal) && c[3].StartsWith('`'))
            .Select(c => c[1].Split(' ', 2))
            .Select(c => (Method: c[0], Path: c[1].Trim('`')))
            .ToList();
        Assert.True(covered.Count > 150, $"Only {covered.Count} covered operations were read.");

        var inner = new FakeDiscordHandler { Override = OtherServersAnswer };
        using var guard = Guard(inner);
        var passed = new List<string>();
        foreach (var (method, path) in covered)
        {
            using var request = Request(method, path);
            try
            {
                (await guard.SendAsync(request, TestContext.Current.CancellationToken)).Dispose();
                passed.Add($"{method} {path}");
            }
            catch (McpException)
            {
            }
        }

        Assert.Equal(botWide.Order(StringComparer.Ordinal), passed.Order(StringComparer.Ordinal));
    }

    private static NetCord.Rest.IRestRequestHandler Guard(FakeDiscordHandler inner)
        => Chordly.Access.GuardedRequestHandler.Wrap(inner, Policies.From(new ChordlyOptions { AllowedGuildIds = Mine }));

    /// <summary>Every look-up says the thing is in another server; everything else succeeds.</summary>
    private static HttpResponseMessage OtherServersAnswer(FakeDiscordHandler.Recorded request)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(request.Method == HttpMethod.Get ? $$$"""{"type":0,"guild_id":"{{{Theirs}}}","guild":{"id":"{{{Theirs}}}"}}""" : "{}"),
        };

    /// <summary>A request for an operation, with every ID in its path and body pointing at another server.</summary>
    private static HttpRequestMessage Request(string method, string path)
    {
        var filled = path
            .Replace("{guild_id}", Theirs, StringComparison.Ordinal)
            .Replace("{channel_id}", "6", StringComparison.Ordinal)
            .Replace("{webhook_channel_id}", "6", StringComparison.Ordinal);
        while (filled.IndexOf('{', StringComparison.Ordinal) is var open and >= 0)
        {
            var close = filled.IndexOf('}', open);
            var name = filled[(open + 1)..close];
            filled = filled[..open] + (name.EndsWith("token", StringComparison.Ordinal) || name == "code" || name == "emoji_name" ? "abc" : "42") + filled[(close + 1)..];
        }

        var request = new HttpRequestMessage(new HttpMethod(method), "https://discord.com/api/v10" + filled);
        if (method is "POST" or "PUT" or "PATCH")
        {
            request.Content = new StringContent($$"""{"recipient_id":"{{Friend}}","channel_id":"6","webhook_channel_id":"6","owner_type":1,"owner_id":"{{Theirs}}"}""");
        }

        return request;
    }
}
