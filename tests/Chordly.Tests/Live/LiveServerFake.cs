using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// A made-up Community server that keeps what is sent to it, with the refusals the server steps count on. It is written from
/// Discord's documentation, so a rehearsal against it shows that the steps ask for what the tools write and put everything back,
/// not that Discord itself behaves so.
/// </summary>
internal sealed partial class LiveServerFake
{
    public const ulong BotId = FakeDiscordHandler.BotId;
    private const string BotRole = "500000000000000001";
    private const string HeldPermissions = "2278190059949303";

    private readonly Dictionary<string, JsonObject> _channels = [];
    private readonly Dictionary<string, JsonObject> _roles = [];
    private readonly Dictionary<string, JsonObject> _rules = [];
    private readonly Dictionary<string, JsonObject> _webhooks = [];
    private readonly Dictionary<string, JsonObject> _messages = [];
    private readonly Dictionary<string, JsonObject> _emoji = [];
    private readonly List<JsonObject> _log = [];
    private ulong _lastId = 700000000000000000;
    private int _countReads;

    /// <summary>A server with a bot, a role for it, a rules channel and an audit log.</summary>
    /// <param name="logged">How many older entries the log has.</param>
    public LiveServerFake(int logged = 250)
    {
        Discord = new FakeDiscordHandler { Override = Answer };
        _roles[GuildId.ToString(CultureInfo.InvariantCulture)] = Role(GuildId.ToString(CultureInfo.InvariantCulture), "@everyone", 0, "1024");
        _roles[BotRole] = Role(BotRole, "test-bot", 5, HeldPermissions);
        for (var i = 0; i < logged; i++)
        {
            Log(12, NextId());
        }
    }

    /// <summary>Discord's answer to a request whose limit starts again in an hour.</summary>
    /// <param name="status">Whether it was taken.</param>
    /// <param name="left">How many more Discord takes until then.</param>
    /// <returns>The answer.</returns>
    public static HttpResponseMessage Limited(HttpStatusCode status, int left)
    {
        HttpResponseMessage answer = new(status) { Content = new StringContent("""{"message":"You are being rate limited.","retry_after":3600,"global":false}""") };
        answer.Headers.Add("X-RateLimit-Bucket", "edits");
        answer.Headers.Add("X-RateLimit-Limit", "10");
        answer.Headers.Add("X-RateLimit-Remaining", left.ToString(CultureInfo.InvariantCulture));
        answer.Headers.Add("X-RateLimit-Reset-After", "3600");
        answer.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        if (status == HttpStatusCode.TooManyRequests)
        {
            answer.Headers.Add("Retry-After", "3600");
            answer.Headers.Add("X-RateLimit-Scope", "user");
        }

        return answer;
    }

    /// <summary>The fake's HTTP layer.</summary>
    public FakeDiscordHandler Discord { get; }

    /// <summary>The server, as the guild routes give it.</summary>
    public JsonObject Guild { get; } = Parse($$"""
        {"id":"{{GuildId}}","name":"Test Guild","owner_id":"222222222222222222","description":null,"verification_level":1,"default_message_notifications":1,"explicit_content_filter":2,
         "afk_channel_id":null,"afk_timeout":300,"system_channel_id":"555000000000000001","system_channel_flags":0,"rules_channel_id":"555000000000000001",
         "public_updates_channel_id":"555000000000000001","safety_alerts_channel_id":null,"preferred_locale":"en-US","premium_progress_bar_enabled":false,"premium_tier":0,
         "premium_subscription_count":0,"approximate_member_count":2,"icon":null,"splash":null,"banner":null,"discovery_splash":null,"home_header":null,"incidents_data":null,
         "features":["COMMUNITY","NEWS","WELCOME_SCREEN_ENABLED"],"roles":[],"emojis":[]}
        """);

    /// <summary>Whether the bot can write in the rules channel. Discord takes no other for it.</summary>
    public bool MayWriteInRules { get; set; }

    /// <summary>The widget's settings.</summary>
    public JsonObject Widget { get; } = Parse("""{"enabled":false,"channel_id":null}""");

    /// <summary>The welcome screen.</summary>
    public JsonObject Welcome { get; } = Parse("""{"description":"Hello","welcome_channels":[{"channel_id":"555000000000000001","description":"Start here","emoji_id":null,"emoji_name":null}]}""");

    /// <summary>The onboarding.</summary>
    public JsonObject Onboarding { get; } = Parse($$"""{"guild_id":"{{GuildId}}","prompts":[],"default_channel_ids":[],"enabled":false,"mode":0}""");

    /// <summary>The bot as a member.</summary>
    public JsonObject Member { get; } = Parse($$"""{"user":{"id":"{{BotId}}","username":"test-bot","discriminator":"0","avatar":null,"bot":true},"nick":"Old name","roles":["{{BotRole}}"],"joined_at":"2026-01-01T00:00:00+00:00","deaf":false,"mute":false,"flags":0}""");

    /// <summary>The templates; a server has one at most.</summary>
    public List<JsonObject> Templates { get; } = [];

    /// <summary>Routes that are refused, as "METHOD /path", with the answer to give.</summary>
    public Dictionary<string, (HttpStatusCode Status, string Json)> Refused { get; } = [];

    /// <summary>What is left of the things the steps make: channels, roles, rules, webhooks and templates.</summary>
    public int Left => _channels.Count + _roles.Count - 2 + _rules.Count + _webhooks.Count + Templates.Count;

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private static JsonObject Role(string id, string name, int position, string permissions)
        => Parse(FakeDiscordHandler.RoleJson(ulong.Parse(id, CultureInfo.InvariantCulture), name, position: position, permissions: ulong.Parse(permissions, CultureInfo.InvariantCulture)));

    private static HttpResponseMessage Json(string? json, HttpStatusCode status = HttpStatusCode.OK)
        => new(json is null ? HttpStatusCode.NoContent : status) { Content = new StringContent(json ?? string.Empty, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Json(JsonNode node) => Json(node.ToJsonString());

    private static HttpResponseMessage Error(int code, HttpStatusCode status = HttpStatusCode.Forbidden) => Json(FakeDiscordHandler.Error(code, "Refused"), status);

    /// <summary>What the server shows of a picture it was given. The same picture has the same hash.</summary>
    /// <param name="picture">The picture as a data URI.</param>
    /// <returns>The hash.</returns>
    public static string HashOf(string picture) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(picture)))[..32];

    private static HttpResponseMessage List(IEnumerable<JsonObject> items) => Json(new JsonArray([.. items.Select(item => item.DeepClone())]));

    /// <summary>Copies the fields that were sent over the ones that are there. An ID sent as a number is kept as text, as Discord does.</summary>
    private static void Merge(JsonObject into, JsonObject sent)
    {
        foreach (var (name, value) in sent)
        {
            into[name] = name.EndsWith("_id", StringComparison.Ordinal) && value is not null ? value.ToString() : Normal(value);
        }

        static JsonNode? Normal(JsonNode? value)
        {
            switch (value)
            {
                case JsonArray list:
                    return new JsonArray([.. list.Select(item => item is JsonValue number && ulong.TryParse(number.ToString(), out var id) && id > int.MaxValue ? JsonValue.Create(number.ToString()) : Normal(item))]);
                case JsonObject fields:
                    var copy = new JsonObject();
                    Merge(copy, fields);
                    return copy;
                default:
                    return value?.DeepClone();
            }
        }
    }

    private string NextId() => (++_lastId).ToString(CultureInfo.InvariantCulture);

    private void Log(int action, string target)
        => _log.Insert(0, new JsonObject
        {
            ["id"] = NextId(),
            ["user_id"] = BotId.ToString(CultureInfo.InvariantCulture),
            ["target_id"] = target,
            ["action_type"] = action,
            ["reason"] = LiveSmokeTests.LiveReason,
            ["changes"] = Parse("""{"list":[{"key":"name","new_value":"x"}]}""")["list"]!.DeepClone(),
        });

    private HttpResponseMessage? Answer(FakeDiscordHandler.Recorded request)
    {
        var question = request.PathAndQuery.IndexOf('?', StringComparison.Ordinal);
        var path = question < 0 ? request.PathAndQuery : request.PathAndQuery[..question];
        if (Refused.TryGetValue($"{request.Method} {path}", out var refusal))
        {
            return Json(refusal.Json, refusal.Status);
        }

        var body = request.Body is null ? null : JsonNode.Parse(request.Body);
        var sent = body as JsonObject ?? [];
        var guild = $"/guilds/{GuildId}";
        var method = request.Method.Method;
        if (path == guild || path.StartsWith(guild + "/", StringComparison.Ordinal))
        {
            var parts = path[guild.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
            return OfGuild(method, parts, sent, body, question < 0 ? string.Empty : Uri.UnescapeDataString(request.PathAndQuery[question..]));
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments switch
        {
            ["users", "@me"] => Json(Member["user"]!),
            ["users", _] => Json("""{"id":"222222222222222222","username":"owner","discriminator":"0","avatar":null}"""),
            ["applications", _, "entitlements"] => Json("[]"),
            ["channels", var channel] => OfChannel(method, channel),
            ["channels", _, "permissions", _] => OnRules(method),
            ["channels", var channel, "webhooks"] when method == "POST" => NewWebhook(channel, sent),
            ["channels", var channel, "webhooks"] => List(_webhooks.Values.Where(hook => LiveJson.Text(hook, "channel_id") == channel)),
            ["channels", var channel, "messages"] => List(_messages.Values.Where(message => LiveJson.Text(message, "channel_id") == channel).Reverse()),
            ["channels", _, "messages", var message] => Json(_messages[message]),
            ["webhooks", var hook] => OfWebhook(method, hook, sent),
            ["webhooks", var hook, _] => Posted(hook, sent, request.PathAndQuery),
            _ => null,
        };
    }

    private HttpResponseMessage? OfGuild(string method, string[] parts, JsonObject sent, JsonNode? body, string query)
    {
        switch (method, parts)
        {
            case ("GET", []):
                return Json(Guild);
            case ("PATCH", []):
                if (sent.ContainsKey("public_updates_channel_id") && LiveJson.Text(sent, "public_updates_channel_id") != LiveJson.Text(Guild, "public_updates_channel_id"))
                {
                    return Error(50013);
                }

                if (LiveJson.Text(sent, "rules_channel_id") is { } rules && !_channels.ContainsKey(rules) && !MayWriteInRules)
                {
                    return Error(50035, HttpStatusCode.BadRequest);
                }

                if (LiveJson.Text(sent, "description") is { } description)
                {
                    sent["description"] = description.Trim();
                }

                // Discord tells a picture's hash and does not take one.
                if (LiveJson.Text(sent, "icon") is { } icon && !icon.StartsWith("data:image/", StringComparison.Ordinal))
                {
                    return Error(50035, HttpStatusCode.BadRequest);
                }

                foreach (var picture in (string[])["icon", "splash", "banner", "discovery_splash", "home_header"])
                {
                    if (sent.ContainsKey(picture))
                    {
                        // An icon needs no perk, and a discovery splash only a Community server; the others are left out without a word.
                        sent[picture] = sent[picture] is null || picture is not ("icon" or "discovery_splash") ? null : HashOf(LiveJson.Text(sent, picture)!);
                    }
                }

                Merge(Guild, sent);
                Log(1, GuildId.ToString(CultureInfo.InvariantCulture));
                return Json(Guild);
            case ("GET", ["widget"]):
                return Json(Widget);
            case ("PATCH", ["widget"]):
                Merge(Widget, sent);
                return Json(Widget);
            case ("GET", ["widget.json"]):
                return Json($$"""{"id":"{{GuildId}}","name":"Test Guild","instant_invite":null,"channels":[],"members":[],"presence_count":1}""");
            case ("GET", ["welcome-screen"]):
                return Json(Welcome);
            case ("PATCH", ["welcome-screen"]):
                return EditWelcome(sent);
            case ("POST", ["emojis"]):
                var emoji = Parse(FakeDiscordHandler.EmojiJson(ulong.Parse(NextId(), CultureInfo.InvariantCulture), LiveJson.Text(sent, "name")!));
                _emoji[LiveJson.Text(emoji, "id")!] = emoji;
                return Json(emoji);
            case ("GET", ["emojis", var id]) when _emoji.TryGetValue(id, out var known):
                return Json(known);
            case ("DELETE", ["emojis", _]):
                return _emoji.Remove(parts[1]) ? new(HttpStatusCode.NoContent) : Error(10014, HttpStatusCode.NotFound);
            case ("GET", ["onboarding"]):
                return Json(Onboarding);
            case ("PUT", ["onboarding"]):
                Merge(Onboarding, sent);
                return Json(Onboarding);
            case ("PUT", ["incident-actions"]):
                Guild["incidents_data"] = sent.DeepClone();
                return Json(sent);
            case ("GET", ["preview"]):
                return Json($$"""{"id":"{{GuildId}}","name":"Test Guild","icon":null,"splash":null,"discovery_splash":null,"emojis":[],"features":["COMMUNITY"],"approximate_member_count":2,"approximate_presence_count":1,"description":null,"stickers":[]}""");
            case ("GET", ["integrations"]):
                return Json("""[{"id":"7","name":"test-bot","type":"discord","enabled":true}]""");
            case ("GET", ["regions"]):
                return Json("""[{"id":"us-east","name":"US East","optimal":true,"deprecated":false,"custom":false}]""");
            case ("GET", ["new-member-welcome"]):
                return Json((string?)null);
            case ("GET", ["requests"]):
                return Json("""{"guild_join_requests":[],"total":0}""");
            case ("GET", ["prune"]):
                return Json("""{"pruned":0}""");
            case ("GET", ["bans", _]):
                return Error(10026, HttpStatusCode.NotFound);
            case ("GET", ["audit-logs"]):
                return Json(LogPage(query));
            case (_, ["templates", ..]):
                return OfTemplates(method, parts, sent);
            case (_, ["channels"]):
                return method == "POST" ? NewChannel(sent) : List(_channels.Values);
            case ("GET", ["webhooks"]):
                return List(_webhooks.Values);
            case (_, ["members", ..]):
                return OfMembers(method, parts, sent);
            case (_, ["roles", ..]):
                return OfRoles(method, parts, sent, body);
            case (_, ["auto-moderation", "rules", ..]):
                return OfRules(method, parts, sent);
            default:
                return null;
        }
    }

    /// <summary>The bot is allowed to write in the rules channel, or no longer.</summary>
    private HttpResponseMessage OnRules(string method)
    {
        MayWriteInRules = method == "PUT";
        return new(HttpStatusCode.NoContent);
    }

    private HttpResponseMessage EditWelcome(JsonObject sent)
    {
        // A null takes away what is there; only a field that is left out stays as it is.
        var features = Guild["features"]!.AsArray();
        foreach (var (name, value) in sent.ToList())
        {
            if (name == "enabled")
            {
                features.RemoveAll(feature => feature!.GetValue<string>() == "WELCOME_SCREEN_ENABLED");
                if (value?.GetValue<bool>() == true)
                {
                    features.Add("WELCOME_SCREEN_ENABLED");
                }
            }
            else
            {
                Merge(Welcome, new JsonObject { [name] = value?.DeepClone() ?? (name == "welcome_channels" ? new JsonArray() : null) });
            }
        }

        // Discord fills in what was not sent of a channel.
        foreach (var channel in Welcome["welcome_channels"]!.AsArray())
        {
            channel!.AsObject().TryAdd("emoji_id", null);
            channel.AsObject().TryAdd("emoji_name", null);
        }

        return Json(Welcome);
    }

    private HttpResponseMessage? OfTemplates(string method, string[] parts, JsonObject sent)
    {
        switch (method)
        {
            case "GET":
                return List(Templates);
            case "POST" when Templates.Count > 0:
                return Error(30031, HttpStatusCode.BadRequest);
            case "POST":
                Templates.Add(Parse($$$"""
                    {"code":"abcDEF123","name":"x","description":null,"usage_count":0,"creator_id":"{{{BotId}}}","creator":{"id":"{{{BotId}}}","username":"test-bot","discriminator":"0","avatar":null},
                     "created_at":"2026-01-01T00:00:00+00:00","updated_at":"2026-01-01T00:00:00+00:00","source_guild_id":"{{{GuildId}}}","is_dirty":null,
                     "serialized_source_guild":{"name":"x","description":null,"region":"us","verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,"preferred_locale":"en-US","afk_timeout":300,"roles":[],"channels":[],"afk_channel_id":null,"system_channel_id":null,"system_channel_flags":0,"icon_hash":null}}
                    """));
                break;
            case "DELETE":
                var deleted = Templates[0];
                Templates.Clear();
                return Json(deleted);
        }

        var template = Templates[0];
        Merge(template, sent);
        if (method == "PUT")
        {
            template["is_dirty"] = null;
        }

        return parts.Length > 2 ? null : Json(template);
    }

    private HttpResponseMessage? OfMembers(string method, string[] parts, JsonObject sent)
    {
        var bot = BotId.ToString(CultureInfo.InvariantCulture);
        switch (method, parts)
        {
            case ("GET", ["members"]):
                return List([Member]);
            case ("GET", ["members", _]):
                return Json(Member);
            case ("PATCH", ["members", "@me"]):
                Merge(Member, sent);
                Log(24, bot);
                return Json(Member);
            case ("PUT", ["members", _, "roles", var role]):
                Member["roles"]!.AsArray().Add(role);
                Log(25, bot);
                return Json((string?)null);
            default:
                return null;
        }
    }

    private HttpResponseMessage? OfRoles(string method, string[] parts, JsonObject sent, JsonNode? body)
    {
        var known = parts.Length > 1 && _roles.TryGetValue(parts[1], out var found) ? found : null;
        switch (method, parts)
        {
            case ("GET", ["roles"]):
                return List(_roles.Values);
            case ("GET", ["roles", "member-counts"]):
                var counts = new JsonObject();
                foreach (var role in Member["roles"]!.AsArray())
                {
                    counts[role!.GetValue<string>()] = 1;
                }

                var answer = Json(counts);
                foreach (var (name, value) in new[] { ("Bucket", "counts"), ("Limit", "3"), ("Remaining", (3 - ++_countReads).ToString(CultureInfo.InvariantCulture)), ("Reset-After", "119"), ("Reset", DateTimeOffset.UtcNow.AddSeconds(119).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)) })
                {
                    answer.Headers.Add("X-RateLimit-" + name, value);
                }

                return answer;
            case ("GET", ["roles", _]):
                return known is null ? Error(10011, HttpStatusCode.NotFound) : Json(known);
            case ("PATCH", ["roles"]):
                var moves = body!.AsArray();
                if (moves.Any(move => move!["position"]!.GetValue<int>() >= 5))
                {
                    return Error(50013);
                }

                foreach (var move in moves)
                {
                    _roles[move!["id"]!.ToString()]["position"] = move["position"]!.DeepClone();
                }

                return List(_roles.Values);
            case ("POST", ["roles"]):
                known = Role(NextId(), "new role", 1, "1024");
                _roles[LiveJson.Text(known, "id")!] = known;
                break;
            case ("DELETE", ["roles", var id]):
                _roles.Remove(id);
                Log(32, id);
                return Json((string?)null);
        }

        if (known is null || RefusedRole(LiveJson.Text(known, "id")!, sent) is { } refused)
        {
            return known is null ? null : Error(RefusedRole(LiveJson.Text(known, "id")!, sent)!.Value);
        }

        Merge(known, sent);
        known["permissions"] = LiveJson.Text(known, "permissions");
        Log(method == "POST" ? 30 : 31, LiveJson.Text(known, "id")!);
        foreach (var template in Templates)
        {
            template["is_dirty"] = true;
        }

        return Json(known);
    }

    /// <summary>Why a role cannot be changed so, as Discord's error code, or null when it can.</summary>
    private static int? RefusedRole(string id, JsonObject sent)
        => id == BotRole ? 50013
            : LiveJson.Text(sent, "colors.secondary_color") is not null ? 670006
            : LiveJson.Text(sent, "icon") is not null || LiveJson.Text(sent, "unicode_emoji") is not null ? 50101
            : LiveJson.Text(sent, "permissions") is { } bits && (ulong.Parse(bits, CultureInfo.InvariantCulture) & ~ulong.Parse(HeldPermissions, CultureInfo.InvariantCulture)) != 0 ? 50013
            : null;

    private HttpResponseMessage? OfRules(string method, string[] parts, JsonObject sent)
    {
        var id = parts.Length > 2 ? parts[2] : null;
        switch (method)
        {
            case "GET":
                return id is null ? List(_rules.Values) : Json(_rules[id]);
            case "DELETE":
                _rules.Remove(id!);
                Log(142, id!);
                return Json((string?)null);
            case "POST":
                id = NextId();
                _rules[id] = Parse($$"""{"id":"{{id}}","guild_id":"{{GuildId}}","creator_id":"{{BotId}}","enabled":false,"exempt_roles":[],"exempt_channels":[]}""");
                break;
        }

        Merge(_rules[id!], sent);

        // The answer has the lists that were not set as empty ones, and no setting of another kind of rule.
        var settings = _rules[id!]["trigger_metadata"] as JsonObject ?? [];
        foreach (var list in (string[])["keyword_filter", "regex_patterns", "allow_list"])
        {
            settings[list] ??= new JsonArray();
        }

        foreach (var action in _rules[id!]["actions"]!.AsArray())
        {
            action!["metadata"] ??= new JsonObject();
        }

        _rules[id!]["trigger_metadata"] = settings.DeepClone();
        Log(method == "POST" ? 140 : 141, id!);
        return Json(_rules[id!]);
    }

    private HttpResponseMessage NewChannel(JsonObject sent)
    {
        var id = NextId();
        var channel = Parse(FakeDiscordHandler.ChannelJson(ulong.Parse(id, CultureInfo.InvariantCulture), 0, GuildId, "x"));
        Merge(channel, sent);
        foreach (var tag in channel["available_tags"]?.AsArray() ?? [])
        {
            tag!["id"] = NextId();
            tag["moderated"] = false;
        }

        _channels[id] = channel;
        return Json(channel);
    }

    private HttpResponseMessage? OfChannel(string method, string id)
    {
        if (!_channels.TryGetValue(id, out var channel))
        {
            if (method == "GET" && id == LiveJson.Text(Guild, "rules_channel_id"))
            {
                return Json($$"""{"id":"{{id}}","type":0,"guild_id":"{{GuildId}}","name":"rules","permission_overwrites":[]}""");
            }

            return Error(10003, HttpStatusCode.NotFound);
        }

        if (method == "DELETE")
        {
            if (LiveJson.Text(Guild, "rules_channel_id") == id || LiveJson.Text(Guild, "public_updates_channel_id") == id)
            {
                return Error(50074, HttpStatusCode.BadRequest);
            }

            _channels.Remove(id);
            foreach (var child in _channels.Where(other => LiveJson.Text(other.Value, "type") == "11" && LiveJson.Text(other.Value, "parent_id") == id).ToList())
            {
                _channels.Remove(child.Key);
            }

            foreach (var hook in _webhooks.Where(hook => LiveJson.Text(hook.Value, "channel_id") == id).ToList())
            {
                _webhooks.Remove(hook.Key);
            }
        }

        return Json(channel);
    }

    private HttpResponseMessage NewWebhook(string channel, JsonObject sent)
    {
        var id = NextId();
        var hook = Parse(FakeDiscordHandler.WebhookJson(ulong.Parse(id, CultureInfo.InvariantCulture), ulong.Parse(channel, CultureInfo.InvariantCulture), "x"));
        _webhooks[id] = hook;
        EditWebhook(hook, sent);
        Log(50, id);
        return Json(hook);
    }

    private HttpResponseMessage OfWebhook(string method, string id, JsonObject sent)
    {
        var hook = _webhooks[id];
        if (method == "DELETE")
        {
            _webhooks.Remove(id);
            Log(52, id);
            return Json((string?)null);
        }

        EditWebhook(hook, sent);
        return Json(hook);
    }

    private static void EditWebhook(JsonObject hook, JsonObject sent)
    {
        if (LiveJson.Text(sent, "avatar") is { } picture)
        {
            sent["avatar"] = "hash-" + picture.Length.ToString(CultureInfo.InvariantCulture);
        }

        Merge(hook, sent);
    }

    private HttpResponseMessage Posted(string hook, JsonObject sent, string address)
    {
        var channel = ThreadId().Match(address) is { Success: true } thread ? thread.Groups[1].Value : LiveJson.Text(_webhooks[hook], "channel_id")!;
        if (LiveJson.Text(sent, "thread_name") is { } name)
        {
            var post = Parse(FakeDiscordHandler.ThreadJson(ulong.Parse(NextId(), CultureInfo.InvariantCulture), ulong.Parse(channel, CultureInfo.InvariantCulture), name));
            Merge(post, new JsonObject { ["applied_tags"] = sent["applied_tags"]?.DeepClone() });
            channel = LiveJson.Text(post, "id")!;
            _channels[channel] = post;
        }

        var id = NextId();
        var message = Parse(FakeDiscordHandler.MessageJson(ulong.Parse(id, CultureInfo.InvariantCulture), ulong.Parse(channel, CultureInfo.InvariantCulture), LiveJson.Text(sent, "content") ?? string.Empty));
        message["flags"] = sent["flags"]?.DeepClone() ?? 0;
        message["embeds"] = sent["embeds"]?.DeepClone() ?? new JsonArray();
        message["author"]!["username"] = LiveJson.Text(sent, "username") ?? "hook";
        message["author"]!["avatar"] = LiveJson.Text(sent, "avatar_url") is null ? null : "a-hash";
        if (sent["poll"] is { } poll)
        {
            message["poll"] = poll.DeepClone();
            message["poll"]!["expiry"] = "2027-01-01T00:00:00+00:00";
            message["poll"]!["allow_multiselect"] ??= false;
            message["poll"]!["layout_type"] = 1;
            var answers = message["poll"]!["answers"]!.AsArray();
            for (var i = 0; i < answers.Count; i++)
            {
                answers[i]!["answer_id"] = i + 1;
            }
        }

        _messages[id] = message;
        return Json(message);
    }

    private JsonObject LogPage(string query)
    {
        var before = Asked("before") is { } id ? ulong.Parse(id, CultureInfo.InvariantCulture) : ulong.MaxValue;
        var entries = _log
            .Where(entry => ulong.Parse(LiveJson.Text(entry, "id")!, CultureInfo.InvariantCulture) < before
                && (Asked("action_type") is not { } action || LiveJson.Text(entry, "action_type") == action))
            .Take(int.Parse(Asked("limit") ?? "50", CultureInfo.InvariantCulture))
            .Select(entry => entry.DeepClone());
        return new JsonObject
        {
            ["audit_log_entries"] = new JsonArray([.. entries]),
            ["users"] = new JsonArray(Member["user"]!.DeepClone()),
            ["application_commands"] = new JsonArray(),
            ["auto_moderation_rules"] = new JsonArray(),
            ["guild_scheduled_events"] = new JsonArray(),
            ["integrations"] = new JsonArray(),
            ["threads"] = new JsonArray(),
            ["webhooks"] = new JsonArray(),
        };

        string? Asked(string name) => Regex.Match(query, $"[?&]{name}=([0-9]+)", RegexOptions.None, TimeSpan.FromSeconds(1)) is { Success: true } found ? found.Groups[1].Value : null;
    }

    [GeneratedRegex(@"[?&]thread_id=(\d+)")]
    private static partial Regex ThreadId();
}
