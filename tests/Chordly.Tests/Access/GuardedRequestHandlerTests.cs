using System.Globalization;
using System.Net;
using System.Text;
using Chordly.Configuration;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord.Rest;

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

    [Theory]
    [InlineData("delete_invite", null, "DELETE /invites/abc")]
    [InlineData("edit_invite_targets", "300", "PUT /invites/abc/target-users/300")]
    public async Task An_invite_discord_hides_is_found_in_the_allowed_servers_list(string tool, string? add, string sent)
    {
        var discord = Discord()
            .On(HttpMethod.Get, "/invites/abc", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden)
            .On(HttpMethod.Get, $"/guilds/{Mine}/invites", "[" + FakeDiscordHandler.InviteJson("abc", 5, guildId: 100) + "]")
            .On(HttpMethod.Delete, "/invites/abc", FakeDiscordHandler.InviteJson("abc", 5, guildId: 100))
            .On(HttpMethod.Put, "/invites/abc/target-users/300", string.Empty, HttpStatusCode.NoContent);
        await using var server = await ServerAsync(discord);

        var (isError, text) = await McpTestHelpers.CallAsync(server, tool, add is null ? [("inviteCode", "abc"), ("guildId", Mine)] : [("inviteCode", "abc"), ("guildId", Mine), ("addUserIds", add)]);

        Assert.False(isError, text);
        Assert.Equal(sent, Sent(discord).Last());
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "ABC")]
    [InlineData(HttpStatusCode.OK, "abcd")]
    [InlineData(HttpStatusCode.OK, "ab")]
    [InlineData(HttpStatusCode.Forbidden, "")]
    public async Task An_invite_discord_hides_and_no_list_holds_is_not_deleted(HttpStatusCode list, string listed)
    {
        var discord = Discord()
            .On(HttpMethod.Get, "/invites/abc", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden)
            .On(HttpMethod.Get, $"/guilds/{Mine}/invites", list == HttpStatusCode.OK ? "[" + FakeDiscordHandler.InviteJson(listed, 5, guildId: 100) + "]" : FakeDiscordHandler.Error(50013, "Missing Permissions"), list);
        using var rest = discord.CreateClient(Policies.From(new() { AllowedGuildIds = Mine }));

        var refused = await Assert.ThrowsAsync<RestException>(() => rest.DeleteInviteAsync("abc", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(50013, refused.Error?.Code);
        NothingChanged(discord);
    }

    /// <summary>Both ways round, as the order in which the servers are searched is not promised.</summary>
    /// <param name="holder">The server whose list holds the invite; the other one refuses.</param>
    /// <param name="other">The other server.</param>
    [Theory]
    [InlineData(Mine, Theirs)]
    [InlineData(Theirs, Mine)]
    public async Task A_hidden_invite_is_found_when_another_allowed_server_refuses_its_list(string holder, string other)
    {
        var discord = HiddenInvite()
            .On(HttpMethod.Get, $"/guilds/{holder}/invites", "[" + FakeDiscordHandler.InviteJson("abc", 5) + "]")
            .On(HttpMethod.Get, $"/guilds/{other}/invites", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden)
            .On(HttpMethod.Delete, "/invites/abc", FakeDiscordHandler.InviteJson("abc", 5));

        using var response = await DeleteInviteAsync(discord, $"{Mine},{Theirs}");

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("DELETE /invites/abc", Sent(discord).Last());
    }

    /// <summary>NetCord waits and tries again only when it is told of the limit; the first refusal reads as a missing permission.</summary>
    /// <param name="limited">The server whose list was asked for too often; the other one does not hold the invite.</param>
    /// <param name="other">The other server.</param>
    [Theory]
    [InlineData(Mine, Theirs)]
    [InlineData(Theirs, Mine)]
    public async Task A_rate_limit_on_a_list_is_passed_on(string limited, string other)
    {
        var discord = HiddenInvite()
            .On(HttpMethod.Get, $"/guilds/{limited}/invites", """{"message":"You are being rate limited.","retry_after":1}""", HttpStatusCode.TooManyRequests)
            .On(HttpMethod.Get, $"/guilds/{other}/invites", "[]");

        using var response = await DeleteInviteAsync(discord, $"{Mine},{Theirs}");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        NothingChanged(discord);
    }

    [Fact]
    public async Task An_invite_of_no_server_is_not_deleted()
    {
        var discord = Discord().On(HttpMethod.Get, "/invites/abc", """{"code":"abc","type":1,"channel":{"id":"9","type":3,"name":"friends"}}""");

        await Assert.ThrowsAsync<McpException>(() => DeleteInviteAsync(discord, Mine));

        NothingChanged(discord);
    }

    /// <summary>A Discord that does not show invite abc, as it is for other people.</summary>
    private static FakeDiscordHandler HiddenInvite()
        => Discord().On(HttpMethod.Get, "/invites/abc", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);

    /// <summary>Asks the guard itself to delete invite abc.</summary>
    /// <param name="discord">The Discord behind it.</param>
    /// <param name="allowed">The allowed servers.</param>
    /// <returns>What the guard answers.</returns>
    private static async Task<HttpResponseMessage> DeleteInviteAsync(FakeDiscordHandler discord, string allowed)
    {
        using var guard = Guard(discord, allowed);
        using var request = new HttpRequestMessage(HttpMethod.Delete, "https://discord.com/api/v10/invites/abc");
        return await guard.SendAsync(request, TestContext.Current.CancellationToken);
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

    [Theory]
    [InlineData("""{"content":"hi","message_reference":{"message_id":"1","channel_id":"6"}}""")]
    [InlineData("""{"message_reference":{"channel_id":"5","channel_id":"6"}}""")]
    [InlineData("""{"message_reference":{"channel_id":"5"},"message_reference":{"channel_id":6}}""")]
    [InlineData("""{"message_reference":{"channel\u005fid":"\u0036"}}""")]
    [InlineData("""{"message_reference":{"channel_id":"5"}} and more""")]
    [InlineData("not JSON")]
    public async Task A_reply_that_reaches_outside_is_refused_however_its_body_is_written(string body)
    {
        var inner = Discord();
        using var guard = Guard(inner);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://discord.com/api/v10/channels/5/messages") { Content = Json(body) };

        await Assert.ThrowsAsync<McpException>(() => guard.SendAsync(request, TestContext.Current.CancellationToken));

        NothingChanged(inner);
    }

    [Fact]
    public async Task A_long_body_is_read_to_its_end_and_still_sent_whole()
    {
        var padding = new string('x', 20_000);
        var inside = $$$"""{"content":"{{{padding}}}","message_reference":{"channel_id":"5"}}""";
        var outside = $$$"""{"content":"{{{padding}}}","message_reference":{"channel_id":"6"}}""";
        var inner = Discord().On(HttpMethod.Post, "/channels/5/messages", "{}");
        using var guard = Guard(inner);
        using var allowed = new HttpRequestMessage(HttpMethod.Post, "https://discord.com/api/v10/channels/5/messages") { Content = Json(inside) };
        using var refused = new HttpRequestMessage(HttpMethod.Post, "https://discord.com/api/v10/channels/5/messages") { Content = Json(outside) };

        using var response = await guard.SendAsync(allowed, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<McpException>(() => guard.SendAsync(refused, TestContext.Current.CancellationToken));

        Assert.Equal(inside, Assert.Single(inner.Requests, r => r.Method == HttpMethod.Post).Body);
    }

    [Fact]
    public async Task A_body_with_files_is_refused_without_being_read()
    {
        var inner = Discord();
        using var guard = Guard(inner);
        using var file = new MemoryStream([1, 2, 3]);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://discord.com/api/v10/channels/5/messages")
        {
            Content = new MultipartFormDataContent { { new StreamContent(file), "files[0]", "a.bin" } },
        };

        await Assert.ThrowsAsync<McpException>(() => guard.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(0, file.Position);
    }

    [Fact]
    public async Task A_webhook_cannot_be_moved_to_another_server()
    {
        var inner = Discord()
            .On(HttpMethod.Get, "/webhooks/8", $$"""{"id":"8","type":1,"guild_id":"{{Mine}}","channel_id":"5"}""")
            .On(HttpMethod.Patch, "/webhooks/8", "{}");
        using var guard = Guard(inner);
        using var move = new HttpRequestMessage(HttpMethod.Patch, "https://discord.com/api/v10/webhooks/8") { Content = Json("""{"channel_id":"6"}""") };
        using var rename = new HttpRequestMessage(HttpMethod.Patch, "https://discord.com/api/v10/webhooks/8") { Content = Json("""{"name":"new"}""") };

        await Assert.ThrowsAsync<McpException>(() => guard.SendAsync(move, TestContext.Current.CancellationToken));
        NothingChanged(inner);

        using var response = await guard.SendAsync(rename, TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_listed_server_past_the_first_200_is_still_shown()
    {
        var others = string.Join(',', Enumerable.Range(1000, 200).Select(n => Server(n.ToString(CultureInfo.InvariantCulture))));
        var discord = new FakeDiscordHandler
        {
            // The first page is 200 servers that are not listed; the listed one is on the second.
            Override = r => r.PathAndQuery.StartsWith("/users/@me/guilds", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[" + (r.PathAndQuery.Contains("after=1199", StringComparison.Ordinal) ? Server(Mine) : others) + "]"),
                }
                : null,
        }.On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null}""");
        await using var server = await ServerAsync(discord);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "get_bot_identity", ("include", "servers"));

        Assert.False(isError, text);
        Assert.Contains($"Server {Mine}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Server 1000", text, StringComparison.Ordinal);
    }

    private static string Server(string id) => $$"""{"id":"{{id}}","name":"Server {{id}}","icon":null,"owner":false,"permissions":"0","features":[]}""";

    [Fact]
    public async Task Entitlements_are_listed_for_the_default_server_when_none_is_named()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null}""")
            .On(HttpMethod.Get, "/applications/111111111111111111/entitlements", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, Mine, configure: o => o.AllowedGuildIds = Mine);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "get_monetization", ("what", "entitlements"));

        Assert.False(isError, text);
        Assert.Contains(discord.Requests, r => r.PathAndQuery.Contains($"guild_id={Mine}", StringComparison.Ordinal));
    }

    // This route is not in Discord's published spec, so the tests that walk the covered operations do not reach it.
    [Fact]
    public async Task The_products_can_be_listed_with_a_server_list()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null}""")
            .On(HttpMethod.Get, "/applications/111111111111111111/skus", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, Mine, configure: o => o.AllowedGuildIds = Mine);

        var (isError, text) = await McpTestHelpers.CallAsync(server, "get_monetization", ("what", "skus"));

        Assert.False(isError, text);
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

        var inner = new FakeDiscordHandler { Override = r => Answer(r, Theirs) };
        using var guard = Guard(inner);
        var passed = new List<string>();
        foreach (var (method, path) in Covered())
        {
            using var request = Request(method, path, Theirs, "6");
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

    // A request the guard does not know is refused too, so the test above cannot show that a route is missing from the guard.
    [Fact]
    public async Task Every_operation_a_tool_covers_still_works_for_a_listed_server()
    {
        var inner = new FakeDiscordHandler { Override = r => Answer(r, Mine) };
        using var guard = Guard(inner, direct: "true");
        var refused = new List<string>();
        foreach (var (method, path) in Covered())
        {
            using var request = Request(method, path, Mine, "5");
            try
            {
                (await guard.SendAsync(request, TestContext.Current.CancellationToken)).Dispose();
            }
            catch (McpException e)
            {
                refused.Add($"{method} {path}: {e.Message}");
            }
        }

        Assert.Empty(refused);
    }

    /// <summary>A body as the client sends it.</summary>
    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    /// <summary>The method and path of every Discord operation that a tool covers.</summary>
    private static List<(string Method, string Path)> Covered()
    {
        var covered = File.ReadAllLines(RepoRoot.File("docs", "API-COVERAGE.md"))
            .Where(l => l.StartsWith("| ", StringComparison.Ordinal))
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .Where(c => c.Length > 3 && c[1].Contains(" `/", StringComparison.Ordinal) && c[3].StartsWith('`'))
            .Select(c => c[1].Split(' ', 2))
            .Select(c => (Method: c[0], Path: c[1].Trim('`')))
            .ToList();
        Assert.True(covered.Count > 150, $"Only {covered.Count} covered operations were read.");
        return covered;
    }

    private static NetCord.Rest.IRestRequestHandler Guard(FakeDiscordHandler inner, string allowed = Mine, string? direct = null)
        => Chordly.Access.GuardedRequestHandler.Wrap(inner, Policies.From(new ChordlyOptions { AllowedGuildIds = allowed, DirectMessages = direct }));

    /// <summary>Every look-up says the thing is in the given server; everything else succeeds.</summary>
    private static HttpResponseMessage Answer(FakeDiscordHandler.Recorded request, string server)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(request.Method == HttpMethod.Get ? $$$"""{"type":0,"guild_id":"{{{server}}}","guild":{"id":"{{{server}}}"}}""" : "{}"),
        };

    /// <summary>A request for an operation, with every ID in its path, query and body pointing at the given server.</summary>
    private static HttpRequestMessage Request(string method, string path, string server, string channel)
    {
        var filled = path
            .Replace("{guild_id}", server, StringComparison.Ordinal)
            .Replace("{channel_id}", channel, StringComparison.Ordinal)
            .Replace("{webhook_channel_id}", channel, StringComparison.Ordinal);
        while (filled.IndexOf('{', StringComparison.Ordinal) is var open and >= 0)
        {
            var close = filled.IndexOf('}', open);
            var name = filled[(open + 1)..close];
            filled = filled[..open] + (name.EndsWith("token", StringComparison.Ordinal) || name == "code" || name == "emoji_name" ? "abc" : "42") + filled[(close + 1)..];
        }

        // The real client always names the server when it lists entitlements under a server list.
        if (method == "GET" && filled.EndsWith("/entitlements", StringComparison.Ordinal))
        {
            filled += "?guild_id=" + server;
        }

        var request = new HttpRequestMessage(new HttpMethod(method), "https://discord.com/api/v10" + filled);
        if (method is "POST" or "PUT" or "PATCH")
        {
            request.Content = Json($$"""{"recipient_id":"{{Friend}}","channel_id":"{{channel}}","webhook_channel_id":"{{channel}}","owner_type":1,"owner_id":"{{server}}"}""");
        }

        return request;
    }
}
