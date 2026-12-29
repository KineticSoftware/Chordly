using Chordly.Access;
using System.Globalization;
using System.Net;
using System.Text;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tests.Support;

/// <summary>An <see cref="IRestRequestHandler"/> that serves canned Discord responses and records requests.</summary>
internal sealed class FakeDiscordHandler : IRestRequestHandler
{
    public sealed record Recorded(HttpMethod Method, string PathAndQuery, string? Body);

    private readonly Dictionary<(string Method, string Path), Func<Recorded, (HttpStatusCode Status, string Json)>> _routes = [];

    private readonly List<(string Method, Func<string, bool> Match, Func<Recorded, (HttpStatusCode Status, string Json)> Respond)> _patternRoutes = [];

    public List<Recorded> Requests { get; } = [];

    /// <summary>When set and it returns a response, that response is used instead of the routes (for rate-limit headers).</summary>
    public Func<Recorded, HttpResponseMessage?>? Override { get; set; }

    public const ulong BotId = 111111111111111111;

    /// <summary>A syntactically valid bot token (base64 of the bot ID, then two segments).</summary>
    public static string Token { get; } =
        Convert.ToBase64String(Encoding.UTF8.GetBytes(BotId.ToString())).TrimEnd('=') + ".abcdef.0123456789012345678901234567";

    public FakeDiscordHandler On(HttpMethod method, string path, string json, HttpStatusCode status = HttpStatusCode.OK)
        => On(method, path, _ => (status, json));

    public FakeDiscordHandler On(HttpMethod method, string path, Func<Recorded, (HttpStatusCode, string)> respond)
    {
        _routes[(method.Method, path)] = respond;
        return this;
    }

    /// <summary>Matches on the unescaped path; used where the path holds an encoded emoji.</summary>
    public FakeDiscordHandler OnPath(HttpMethod method, Func<string, bool> match, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _patternRoutes.Add((method.Method, match, _ => (status, json)));
        return this;
    }

    /// <summary>A client that reaches this fake through the same handlers, in the same order, as the server's own.</summary>
    public RestClient CreateClient(AccessPolicy? policy = null, bool preview = false)
        => new(new BotToken(Token), new RestClientConfiguration { RequestHandler = GuardedRequestHandler.Wrap(preview ? new PreviewRequestHandler(this) : this, policy ?? Policies.Open) });

    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri!.AbsolutePath;
        // Drop the "/api/v10" prefix NetCord adds.
        var apiIndex = path.IndexOf("/v10", StringComparison.Ordinal);
        if (apiIndex >= 0)
        {
            path = path[(apiIndex + 4)..];
        }

        var recorded = new Recorded(request.Method, path + request.RequestUri.Query, body);
        ApiRoutes.Record(request.Method.Method, path);
        Requests.Add(recorded);

        if (Override?.Invoke(recorded) is { } custom)
        {
            return custom;
        }

        if (!_routes.TryGetValue((request.Method.Method, path), out var respond))
        {
            var unescaped = Uri.UnescapeDataString(path);
            respond = _patternRoutes.FirstOrDefault(r => r.Method == request.Method.Method && r.Match(unescaped)).Respond;
        }

        if (respond is null)
        {
            return Json(HttpStatusCode.NotFound, """{"code":0,"message":"404: Not Found"}""");
        }

        var (status, json) = respond(recorded);
        return Json(status, json);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>An empty list that was the last request Discord allows for an hour.</summary>
    public static HttpResponseMessage LimitUsedUp()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        response.Headers.Add("X-RateLimit-Bucket", "abc");
        response.Headers.Add("X-RateLimit-Limit", "10");
        response.Headers.Add("X-RateLimit-Remaining", "0");
        response.Headers.Add("X-RateLimit-Reset-After", "3600");
        response.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        return response;
    }

    public void AddDefaultHeader(string name, IEnumerable<string> values)
    {
    }

    public void Dispose()
    {
    }

    public static string MessageJson(
        ulong id, ulong channelId, string content, string author = "alice", ulong authorId = 222222222222222222, string? extra = null,
        string attachments = "[]", int type = 0, string? messageReference = null, string? referencedMessage = null, string embeds = "[]")
        => $$"""
        {"id":"{{id}}","channel_id":"{{channelId}}","author":{"id":"{{authorId}}","username":"{{author}}","discriminator":"0","avatar":null},
         "content":{{System.Text.Json.JsonSerializer.Serialize(content)}},"timestamp":"2026-12-15T12:00:00.000000+00:00","edited_timestamp":null,
         "tts":false,"mention_everyone":false,"mentions":[],"mention_roles":[],"attachments":{{attachments}},"embeds":{{embeds}},"pinned":false,"type":{{type}}
         {{(messageReference is null ? "" : $",\"message_reference\":{messageReference}")}}{{(referencedMessage is null ? "" : $",\"referenced_message\":{referencedMessage}")}}{{extra}}}
        """;

    /// <summary>A forward as Discord sends it: nothing of its own, a reference to the original and a snapshot of it.</summary>
    /// <param name="id">The message's ID.</param>
    /// <param name="channelId">The channel it was forwarded into.</param>
    /// <param name="content">The forwarded text.</param>
    /// <param name="attachments">The forwarded files, as a JSON list.</param>
    /// <returns>The JSON.</returns>
    public static string ForwardJson(ulong id, ulong channelId, string content, string attachments = "[]")
        => MessageJson(
            id, channelId, string.Empty, messageReference: $$"""{"type":1,"message_id":"5","channel_id":"{{channelId}}"}""",
            extra: $$""","message_snapshots":[{"message":{"type":0,"content":{{System.Text.Json.JsonSerializer.Serialize(content)}},"attachments":{{attachments}},"embeds":[],"timestamp":"2026-12-01T08:00:00+00:00","edited_timestamp":null,"flags":0,"mentions":[],"mention_roles":[]} }]""");

    public static string ChannelJson(ulong id, int type, ulong guildId, string name, ulong? parentId = null, int position = 0)
        => $$"""
        {"id":"{{id}}","type":{{type}},"guild_id":"{{guildId}}","name":"{{name}}","position":{{position}},
         "parent_id":{{(parentId is null ? "null" : $"\"{parentId}\"")}},"topic":null,"nsfw":false,"rate_limit_per_user":0,"bitrate":64000,"user_limit":0,"permission_overwrites":[]}
        """;

    public static string MemberJson(ulong id, string username, string? nick = null, string? globalName = null, bool bot = false, string roles = "\"1\"")
        => $$"""
        {"user":{"id":"{{id}}","username":"{{username}}","discriminator":"0","global_name":{{(globalName is null ? "null" : $"\"{globalName}\"")}},"avatar":null,"bot":{{(bot ? "true" : "false")}}},
         "nick":{{(nick is null ? "null" : $"\"{nick}\"")}},"roles":[{{roles}}],"joined_at":"2026-01-01T00:00:00.000000+00:00","deaf":false,"mute":false,"flags":0}
        """;

    public static string DmChannelJson(ulong id, ulong userId)
        => $$"""{"id":"{{id}}","type":1,"recipients":[{"id":"{{userId}}","username":"dana","discriminator":"0","avatar":null}],"last_message_id":null}""";

    public const string WebhookToken = "abcdefghijklmnopqrstuvwxyz0123456789";

    public static string RoleJson(ulong id, string name, int color = 0, int position = 1, ulong permissions = 0, bool hoist = false, bool mentionable = false, bool managed = false)
        => $$"""
        {"id":"{{id}}","name":"{{name}}","color":{{color}},"colors":{"primary_color":{{color}},"secondary_color":null,"tertiary_color":null},"hoist":{{(hoist ? "true" : "false")}},
         "position":{{position}},"permissions":"{{permissions}}","managed":{{(managed ? "true" : "false")}},"mentionable":{{(mentionable ? "true" : "false")}},"flags":0}
        """;

    public static string EmojiJson(ulong id, string name, bool animated = false, string roles = "[]")
        => $$"""{"id":"{{id}}","name":"{{name}}","roles":{{roles}},"animated":{{(animated ? "true" : "false")}},"available":true,"managed":false,"require_colons":true}""";

    public static string WebhookJson(ulong id, ulong channelId, string name, ulong guildId = GuildIdValue)
        => $$"""{"id":"{{id}}","type":1,"guild_id":"{{guildId}}","channel_id":"{{channelId}}","name":"{{name}}","avatar":null,"token":"{{WebhookToken}}","application_id":null}""";

    public const ulong GuildIdValue = 444444444444444444;

    public static string BanJson(ulong userId, string username, string? reason)
        => $$$"""{"reason":{{{(reason is null ? "null" : System.Text.Json.JsonSerializer.Serialize(reason))}}},"user":{"id":"{{{userId}}}","username":"{{{username}}}","discriminator":"0","avatar":null}}""";

    public static string InviteJson(string code, ulong channelId, int uses = 2, int maxUses = 0, int maxAge = 86400, ulong guildId = GuildIdValue)
        => $$"""
        {"type":0,"code":"{{code}}","guild":{"id":"{{guildId}}","name":"Test Server"},"channel":{"id":"{{channelId}}","type":0,"name":"general"},
         "inviter":{"id":"222222222222222222","username":"alice","discriminator":"0","avatar":null},"uses":{{uses}},"max_uses":{{maxUses}},"max_age":{{maxAge}},"temporary":false,
         "created_at":"2026-12-15T12:00:00.000000+00:00","approximate_member_count":10,"approximate_presence_count":5}
        """;

    public static string EventJson(ulong id, string name, int entityType = 3, int status = 1, string? location = "Park", ulong? channelId = null, string? recurrenceRule = null)
        => $$"""
        {"id":"{{id}}","guild_id":"{{GuildIdValue}}","channel_id":{{(channelId is null ? "null" : $"\"{channelId}\"")}},"creator_id":"222222222222222222","name":"{{name}}","description":"d",
         "scheduled_start_time":"2027-01-15T18:00:00+00:00","scheduled_end_time":"2027-01-15T19:00:00+00:00","privacy_level":2,"status":{{status}},"entity_type":{{entityType}},
         "entity_id":null,"entity_metadata":{{(location is null ? "null" : $"{{\"location\":\"{location}\"}}")}},"user_count":4,"recurrence_rule":{{recurrenceRule ?? "null"}}}
        """;

    public static string ThreadJson(ulong id, ulong parentId, string name, bool archived = false, bool locked = false, int flags = 0, ulong guildId = GuildIdValue)
        => $$$"""
        {"id":"{{{id}}}","type":11,"guild_id":"{{{guildId}}}","parent_id":"{{{parentId}}}","owner_id":"222222222222222222","name":"{{{name}}}","message_count":3,"member_count":2,"flags":{{{flags}}},
         "thread_metadata":{"archived":{{{(archived ? "true" : "false")}}},"auto_archive_duration":1440,"archive_timestamp":"2026-12-15T12:00:00.000000+00:00","locked":{{{(locked ? "true" : "false")}}},"create_timestamp":"2026-12-14T12:00:00.000000+00:00"}}
        """;

    public const ulong BugTag = 888000000000000001;

    public static string ForumJson(ulong id, string name, ulong guildId = GuildIdValue)
        => $$"""
        {"id":"{{id}}","type":15,"guild_id":"{{guildId}}","name":"{{name}}","position":0,"parent_id":null,"topic":"Be kind","nsfw":false,"rate_limit_per_user":0,"permission_overwrites":[],
         "available_tags":[{"id":"{{BugTag}}","name":"Bug","moderated":false,"emoji_id":null,"emoji_name":null}],"default_sort_order":0,"default_forum_layout":1,"flags":0}
        """;

    public static string Error(int code, string message) => $$"""{"code":{{code}},"message":"{{message}}"}""";
}
