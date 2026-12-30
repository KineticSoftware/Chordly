using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;
using Chordly.Tests.Support;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// A made-up server with two bots that keeps what is sent to it and refuses what a bot has no permission for. It is written from
/// Discord's documentation, so a rehearsal against it shows that the steps look for what the tools write and put everything back,
/// not that Discord itself behaves so.
/// </summary>
internal sealed partial class LiveMembersFake
{
    public const string Bot = "111111111111111111", Member = "222222222222222222", Target = "555555555555555555";

    private const string Guild = "444444444444444444", Owner = "999999999999999999", BotRole = "500000000000000001", InviteCodes = "abcdefgh";

    /// <summary>All the test bot has: everything but Administrator and Mention Everyone.</summary>
    private const Permissions Held = (Permissions)((1UL << 53) - 1) & ~(Permissions.Administrator | Permissions.MentionEveryone);

    private readonly Dictionary<string, JsonObject> _channels = [], _messages = [], _rules = [], _events = [], _stages = [];
    private readonly Dictionary<string, HashSet<string>> _threadMembers = [], _invites = [];
    private readonly Dictionary<(string Message, string Emoji), HashSet<string>> _reactions = [];
    private readonly Dictionary<string, string> _inviters = [], _inviteChannels = [];
    private readonly List<JsonObject> _log = [];
    private ulong _lastId = 700000000000000000;
    private int _gatewayRead;
    private string? _voice;
    private bool _mute, _deaf, _suppressed;

    /// <summary>A server with the two bots as members and a role for the first.</summary>
    /// <param name="everyone">What every member may do besides seeing channels.</param>
    public LiveMembersFake(Permissions everyone = 0)
    {
        Everyone = Permissions.ViewChannel | everyone;
        ByBot = new FakeDiscordHandler { Override = request => Answer(Bot, request) };
        ByMember = new FakeDiscordHandler { Override = request => Answer(Member, request) };
        Roles[Guild] = Role(Guild, "@everyone", 0, (ulong)Everyone);
        Roles[BotRole] = Role(BotRole, "test-bot", 5, (ulong)Held);
        Members[Bot] = Person(Bot, "test-bot", BotRole);
        Members[Member] = Person(Member, "member-bot");
    }

    /// <summary>What answers the test bot.</summary>
    public FakeDiscordHandler ByBot { get; }

    /// <summary>What answers the member bot.</summary>
    public FakeDiscordHandler ByMember { get; }

    /// <summary>The gateway the member bot joins voice with.</summary>
    public FakeGateway? Voice { get; set; }

    /// <summary>The members, by ID.</summary>
    public Dictionary<string, JsonObject> Members { get; } = [];

    /// <summary>The roles, by ID.</summary>
    public Dictionary<string, JsonObject> Roles { get; } = [];

    /// <summary>The bans with their reasons, by user ID.</summary>
    public Dictionary<string, string?> Bans { get; } = [];

    /// <summary>The flags of the test bot's application.</summary>
    public int BotFlags { get; private set; } = (int)(ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.GatewayMessageContentLimited);

    /// <summary>Whether the account that should be nobody exists.</summary>
    public bool NobodyExists { get; set; }

    /// <summary>What is left of the things the steps make.</summary>
    public int Left => _channels.Count + Roles.Count - 2 + _rules.Count + _events.Count + Bans.Count;

    /// <summary>What every member may do.</summary>
    public Permissions Everyone { get; }

    /// <summary>What the member bot may do on the server.</summary>
    public Permissions MemberPermissions => OnServer(Member);

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private static ulong Number(string id) => ulong.Parse(id, CultureInfo.InvariantCulture);

    private static JsonObject Role(string id, string name, int position, ulong permissions) => Parse(FakeDiscordHandler.RoleJson(Number(id), name, position: position, permissions: permissions));

    private static JsonObject Account(string id, string name) => Parse($$"""{"id":"{{id}}","username":"{{name}}","discriminator":"0","avatar":null,"bot":true}""");

    private static JsonObject Person(string id, string name, params string[] roles)
        => Parse(FakeDiscordHandler.MemberJson(Number(id), name, bot: true, roles: string.Join(',', roles.Select(role => $"\"{role}\""))));

    private static HttpResponseMessage Json(JsonNode? node) => new(HttpStatusCode.OK) { Content = new StringContent(node?.ToJsonString() ?? "null", Encoding.UTF8, "application/json") };

    private static HttpResponseMessage List(IEnumerable<JsonObject> items) => Json(new JsonArray([.. items.Select(item => item.DeepClone())]));

    private static HttpResponseMessage Done() => new(HttpStatusCode.NoContent);

    private static HttpResponseMessage Error(int code, HttpStatusCode status = HttpStatusCode.NotFound)
        => new(status) { Content = new StringContent(FakeDiscordHandler.Error(code, "Refused"), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Denied(int code = 50013) => Error(code, HttpStatusCode.Forbidden);

    private string NextId() => (++_lastId).ToString(CultureInfo.InvariantCulture);

    private void Log(int action, string target, string? reason, string by = Bot)
        => _log.Insert(0, new JsonObject
        {
            ["id"] = NextId(),
            ["user_id"] = by,
            ["target_id"] = target,
            ["action_type"] = action,
            ["changes"] = new JsonArray(),
            ["reason"] = reason,
        });

    private Permissions OnServer(string user)
        => user == Bot ? Held : Members[user]["roles"]!.AsArray().Aggregate(PermissionsOf(Guild), (all, role) => all | PermissionsOf((string)role!));

    private Permissions PermissionsOf(string role) => (Permissions)Number((string)Roles[role]["permissions"]!);

    private Permissions In(string channel, string user)
    {
        var all = OnServer(user);
        var holder = _channels[channel]["thread_metadata"] is null ? _channels[channel] : _channels[(string)_channels[channel]["parent_id"]!];
        foreach (var overwrite in holder["permission_overwrites"]!.AsArray().Where(overwrite => overwrite!["id"]!.ToString() == user))
        {
            all = (all & ~(Permissions)Number((string)overwrite!["deny"]!)) | (Permissions)Number((string)overwrite["allow"]!);
        }

        return all;
    }

    private int HighestRole(string user) => Members[user]["roles"]!.AsArray().Select(role => (int)Roles[(string)role!]["position"]!).DefaultIfEmpty(0).Max();

    private bool IsTimedOut(string user) => Members[user]["communication_disabled_until"] is not null;

    /// <summary>Discord's rule for a request with a reason: the header holds it, and the fake keeps no headers, so it is assumed.</summary>
    private static string Reason => LiveSmokeTests.MembersReason;

    private HttpResponseMessage? Answer(string by, FakeDiscordHandler.Recorded request)
    {
        var parts = request.PathAndQuery.Split('?');
        var path = parts[0].Trim('/').Split('/');
        var query = HttpUtility.ParseQueryString(parts.Length > 1 ? parts[1] : string.Empty);
        var body = request.Body is { Length: > 0 } text && text.TrimStart()[0] is '{' or '[' ? JsonNode.Parse(request.Body!) : null;
        lock (_channels)
        {
            return path[0] switch
            {
                "users" => path.Length == 3 ? Json(new JsonArray(new JsonObject { ["id"] = Guild, ["name"] = "Test Guild" })) : User(by, path),
                "applications" => Application(by, request.Method, body),
                "guilds" => OnGuild(by, request.Method.Method, path, query, body),
                "channels" => OnChannel(by, request.Method.Method, path, body),
                "invites" => OnInvite(by, request, path, body),
                "stage-instances" => OnStage(by, request.Method.Method, path, body),
                _ => null,
            };
        }
    }

    private HttpResponseMessage User(string by, string[] path)
    {
        var id = path[1] == "@me" ? by : path[1];
        return id switch
        {
            Bot => Json(Account(Bot, "test-bot")),
            Member => Json(Account(Member, "member-bot")),
            Target => Json(Account(Target, "ban-target")),
            Owner => Json(Account(Owner, "owner")),
            _ => NobodyExists ? Json(Account(id, "somebody")) : Error(10013),
        };
    }

    private HttpResponseMessage Application(string by, HttpMethod method, JsonNode? body)
    {
        if (method == HttpMethod.Patch)
        {
            BotFlags = (int)body!["flags"]!;
        }

        return Json(Parse($$"""{"id":"{{by}}","name":"a bot","icon":null,"description":"","bot_public":false,"bot_require_code_grant":false,"verify_key":"","team":null,"flags":{{(by == Bot ? BotFlags : 0)}}}"""));
    }

    private HttpResponseMessage? OnGuild(string by, string method, string[] path, NameValueCollection query, JsonNode? body)
    {
        var may = OnServer(by);
        if (path.Length == 2)
        {
            var roles = string.Join(',', Roles.Values.Select(role => role.ToJsonString()));
            return Json(Parse($$"""{"id":"{{Guild}}","name":"Test Guild","owner_id":"{{Owner}}","features":[],"emojis":[],"stickers":[],"roles":[{{roles}}],"verification_level":1,"default_message_notifications":0,"explicit_content_filter":0,"afk_timeout":300,"system_channel_flags":0,"premium_tier":0,"preferred_locale":"en-US","premium_progress_bar_enabled":false,"nsfw_level":0,"mfa_level":0,"approximate_member_count":2,"approximate_presence_count":1}"""));
        }

        switch (method, path[2])
        {
            case ("GET", "roles"):
                return List(Roles.Values);
            case ("POST" or "PATCH" or "DELETE", "roles"):
                return may.HasFlag(Permissions.ManageRoles) ? ChangeRole(by, method, path, body) : Denied();
            case ("GET", "channels"):
                return List(_channels.Values.Where(channel => channel["thread_metadata"] is null && In((string)channel["id"]!, by).HasFlag(Permissions.ViewChannel)));
            case ("POST", "channels"):
                return Json(MakeChannel(body!.AsObject()));
            case ("PATCH", "channels"):
                return may.HasFlag(Permissions.ManageChannels) ? Done() : Denied();
            case ("GET", "permissions"):
                return Json(new JsonObject { ["permissions"] = ((ulong)OnServer(path[4])).ToString(CultureInfo.InvariantCulture) });
            case (_, "members"):
                return OnMember(by, method, path, body);
            case (_, "bans" or "bulk-ban"):
                return OnBan(method, path, may, body, by);
            case ("GET", "voice-states"):
                HearVoice();
                return _voice is null || path[3] != Member ? Error(10065) : Json(VoiceState());
            case ("PATCH", "voice-states"):
                return Suppress(by, path, body!);
            case ("GET", "audit-logs"):
                return may.HasFlag(Permissions.ViewAuditLog) ? Json(AuditLog(query)) : Denied();
            case ("GET", "widget"):
                return may.HasFlag(Permissions.ManageGuild) ? Json(Parse("""{"enabled":false,"channel_id":null}""")) : Denied();
            case ("GET", "invites"):
                return (may & (Permissions.ManageGuild | Permissions.ViewAuditLog)) != 0 ? List(_invites.Keys.Select(code => Parse(FakeDiscordHandler.InviteJson(code, Number(_inviteChannels[code]))))) : Denied();
            case ("GET", "requests"):
                return may.HasFlag(Permissions.ManageGuild) ? Json(new JsonObject { ["guild_join_requests"] = new JsonArray(), ["total"] = 0 }) : Denied();
            case ("GET", "integrations"):
                return may.HasFlag(Permissions.ManageGuild) ? Json(new JsonArray()) : Denied();
            case ("GET", "prune"):
                return may.HasFlag(Permissions.ManageGuild | Permissions.KickUsers) ? Json(new JsonObject { ["pruned"] = 0 }) : Denied();
            case (_, "auto-moderation"):
                return OnRule(method, path, may, body);
            case (_, "scheduled-events"):
                return OnEvent(by, method, path, may, body);
            default:
                return null;
        }
    }

    private HttpResponseMessage? ChangeRole(string by, string method, string[] path, JsonNode? body)
    {
        if (method == "PATCH" && path.Length == 3)
        {
            foreach (var move in body!.AsArray())
            {
                Roles[move!["id"]!.ToString()]["position"] = (int)move["position"]!;
            }

            return List(Roles.Values);
        }

        if (method == "POST")
        {
            var id = NextId();
            Roles[id] = Role(id, (string)body!["name"]!, 1, body["permissions"] is { } given ? Number(given.ToString()) : 0);
            return Json(Roles[id].DeepClone());
        }

        if (HighestRole(by) <= (int)Roles[path[3]]["position"]!)
        {
            return Denied();
        }

        if (method == "DELETE")
        {
            Roles.Remove(path[3]);
            foreach (var member in Members.Values)
            {
                Take(member, path[3]);
            }

            return Done();
        }

        foreach (var (name, value) in body!.AsObject())
        {
            Roles[path[3]][name] = name == "permissions" ? value!.ToString() : value?.DeepClone();
        }

        return Json(Roles[path[3]].DeepClone());
    }

    private static void Take(JsonObject member, string role)
        => member["roles"] = new JsonArray([.. member["roles"]!.AsArray().Where(held => (string?)held != role).Select(held => held!.DeepClone())]);

    private HttpResponseMessage? OnMember(string by, string method, string[] path, JsonNode? body)
    {
        var user = path[3] == "@me" ? by : path[3];
        if (!Members.TryGetValue(user, out var member))
        {
            return Error(user == Target ? 10007 : 10013);
        }

        var may = OnServer(by);
        if (path.Length > 4)
        {
            if (!may.HasFlag(Permissions.ManageRoles) || HighestRole(by) <= (int)Roles[path[5]]["position"]!)
            {
                return Denied(50001);
            }

            Take(member, path[5]);
            if (method == "PUT")
            {
                member["roles"]!.AsArray().Add((JsonNode)path[5]);
            }

            Log(25, user, Reason);
            return Done();
        }

        if (method == "GET")
        {
            return Json(member.DeepClone());
        }

        if (method != "PATCH")
        {
            throw new InvalidOperationException("The steps must not kick a member.");
        }

        return ChangeMember(by, user, member, path[3] == "@me", may, body!.AsObject());
    }

    private HttpResponseMessage ChangeMember(string by, string user, JsonObject member, bool self, Permissions may, JsonObject body)
    {
        HearVoice();
        foreach (var (name, value) in body)
        {
            var needs = name switch
            {
                "nick" => self ? Permissions.ChangeNickname : Permissions.ManageNicknames,
                "communication_disabled_until" => Permissions.ModerateUsers,
                "mute" => Permissions.MuteUsers,
                "deaf" => Permissions.DeafenUsers,
                "channel_id" => Permissions.MoveUsers,
                _ => Permissions.ManageGuild,
            };
            if (name is "mute" or "deaf" or "channel_id" && _voice is null)
            {
                return Error(40032, HttpStatusCode.BadRequest);
            }

            if (!may.HasFlag(needs) || (name == "nick" && !self && HighestRole(by) <= HighestRole(user)))
            {
                return Denied();
            }

            switch (name)
            {
                case "mute":
                    _mute = (bool)value!;
                    break;
                case "deaf":
                    _deaf = (bool)value!;
                    break;
                case "channel_id":
                    _voice = value?.ToString();
                    break;
                default:
                    member[name] = value?.DeepClone();
                    break;
            }
        }

        Log(24, user, Reason);
        return Json(member.DeepClone());
    }

    private HttpResponseMessage OnBan(string method, string[] path, Permissions may, JsonNode? body, string by)
    {
        if (!may.HasFlag(Permissions.BanUsers) && !(method == "GET" && may.HasFlag(Permissions.ViewAuditLog)))
        {
            return Denied();
        }

        if (path[2] == "bulk-ban")
        {
            if (!may.HasFlag(Permissions.ManageGuild))
            {
                return Denied();
            }

            var users = body!["user_ids"]!.AsArray().Select(id => id!.ToString()).ToList();
            Ban(users[0], by);
            return Json(new JsonObject { ["banned_users"] = new JsonArray(users[0]), ["failed_users"] = new JsonArray([.. users.Skip(1).Select(id => (JsonNode)id)]) });
        }

        if (path.Length == 3)
        {
            return Json(new JsonArray([.. Bans.Select(ban => JsonNode.Parse(FakeDiscordHandler.BanJson(Number(ban.Key), "ban-target", ban.Value)))]));
        }

        switch (method)
        {
            case "PUT":
                Ban(path[3], by);
                return Done();
            case "DELETE":
                Log(23, path[3], Reason, by);
                return Bans.Remove(path[3]) ? Done() : Error(10026);
            default:
                return Bans.TryGetValue(path[3], out var reason) ? Json(JsonNode.Parse(FakeDiscordHandler.BanJson(Number(path[3]), "ban-target", reason))) : Error(10026);
        }
    }

    private void Ban(string user, string by)
    {
        if (user != Target)
        {
            throw new InvalidOperationException("The steps must ban nobody but the ban target.");
        }

        Bans[user] = by == Bot ? Reason : null;
        Log(22, user, Reason, by);
    }

    /// <summary>Takes in what the member bot sent over the gateway: which voice channel it wants to be in.</summary>
    private void HearVoice()
    {
        for (var sent = Voice?.Sent ?? []; _gatewayRead < sent.Count; _gatewayRead++)
        {
            var message = JsonNode.Parse(sent[_gatewayRead])!;
            if ((int?)message["op"] == 4)
            {
                _voice = message["d"]!["channel_id"]?.ToString();
                _suppressed = _voice is not null && (int)_channels[_voice]["type"]! == 13;
            }
        }
    }

    private JsonObject VoiceState() => new()
    {
        ["guild_id"] = Guild,
        ["channel_id"] = _voice,
        ["user_id"] = Member,
        ["session_id"] = "s",
        ["deaf"] = _deaf,
        ["mute"] = _mute,
        ["self_deaf"] = false,
        ["self_mute"] = true,
        ["self_video"] = false,
        ["suppress"] = _suppressed,
        ["request_to_speak_timestamp"] = null,
    };

    private HttpResponseMessage Suppress(string by, string[] path, JsonNode body)
    {
        HearVoice();
        if ((path[3] == "@me" ? by : path[3]) != Member || _voice != body["channel_id"]!.ToString())
        {
            return Error(10065);
        }

        if (!In(_voice, by).HasFlag(Permissions.MuteUsers))
        {
            return Denied();
        }

        _suppressed = (bool)body["suppress"]!;
        return Done();
    }

    private JsonObject AuditLog(NameValueCollection query)
        => new()
        {
            ["audit_log_entries"] = new JsonArray([.. _log.Where(entry => query["action_type"] is not { } action || entry["action_type"]!.ToString() == action).Take(100).Select(entry => entry.DeepClone())]),
            ["users"] = new JsonArray(Account(Bot, "test-bot")),
            ["webhooks"] = new JsonArray(),
            ["integrations"] = new JsonArray(),
            ["threads"] = new JsonArray(),
            ["guild_scheduled_events"] = new JsonArray(),
            ["auto_moderation_rules"] = new JsonArray(),
            ["application_commands"] = new JsonArray(),
        };

    private HttpResponseMessage OnRule(string method, string[] path, Permissions may, JsonNode? body)
    {
        if (!may.HasFlag(Permissions.ManageGuild))
        {
            return Denied();
        }

        if (method == "POST")
        {
            if (!may.HasFlag(Permissions.ModerateUsers) && body!["actions"]!.AsArray().Any(action => (int)action!["type"]! == 3))
            {
                return Denied();
            }

            var rule = body!.DeepClone().AsObject();
            rule["id"] = NextId();
            rule["guild_id"] = Guild;
            rule["creator_id"] = Bot;
            rule["exempt_roles"] ??= new JsonArray();
            rule["exempt_channels"] ??= new JsonArray();
            _rules[(string)rule["id"]!] = rule;
            return Json(rule.DeepClone());
        }

        _rules.Remove(path[4]);
        return Done();
    }

    private HttpResponseMessage OnEvent(string by, string method, string[] path, Permissions may, JsonNode? body)
    {
        if (method == "POST")
        {
            var made = Parse(FakeDiscordHandler.EventJson(Number(NextId()), (string)body!["name"]!));
            _events[(string)made["id"]!] = made;
            return Json(made.DeepClone());
        }

        var found = _events[path[3]];
        if (method == "GET")
        {
            return Json(found.DeepClone());
        }

        if (by != Bot && !may.HasFlag(Permissions.ManageEvents))
        {
            return Denied();
        }

        if (method == "DELETE")
        {
            _events.Remove(path[3]);
            return Done();
        }

        found["name"] = (string)body!["name"]!;
        return Json(found.DeepClone());
    }

    [GeneratedRegex(@"\b\d{17,20}\b")]
    private static partial Regex Ids();
}
