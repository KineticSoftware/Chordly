using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>
/// A made-up test server behind <see cref="FakeDiscordHandler"/> that keeps what it is sent, so that a restore can be run against
/// it and then run again. It answers only what the restore asks.
/// </summary>
internal sealed class LiveRestoreFake
{
    public const ulong Guild = FakeDiscordHandler.GuildIdValue;
    public const ulong Bot = FakeDiscordHandler.BotId;
    public const ulong Member = 222222222222222222;
    public const ulong Target = 333333333333333333;

    public const string General = "900000000000000001", Rules = "900000000000000002", Lounge = "900000000000000003";

    private int _pictures;

    /// <summary>The first test bot, which most tests are about.</summary>
    private readonly Account _first = new(Bot);

    private readonly Dictionary<string, Account> _others = new(StringComparer.Ordinal);

    public LiveRestoreFake()
    {
        Handler.Override = request => Answer(_first, request);
        Lists[$"/guilds/{Guild}/channels"] = [Channel(General, "general"), Channel(Rules, "rules"), Channel(Lounge, "lounge", 2)];
        foreach (var path in (string[])
            [
                $"/guilds/{Guild}/roles", $"/guilds/{Guild}/scheduled-events", $"/guilds/{Guild}/auto-moderation/rules", $"/guilds/{Guild}/templates",
                $"/guilds/{Guild}/emojis", $"/guilds/{Guild}/stickers", $"/guilds/{Guild}/soundboard-sounds",
                $"/applications/{Bot}/emojis", $"/applications/{Bot}/commands",
            ])
        {
            Lists[path] = [];
        }

        Members[Bot] = new JsonObject { ["nick"] = null, ["avatar"] = null, ["banner"] = null, ["roles"] = new JsonArray() };
        Members[Member] = new JsonObject { ["nick"] = null, ["flags"] = 0, ["mute"] = false, ["deaf"] = false, ["roles"] = new JsonArray() };
    }

    public FakeDiscordHandler Handler => _first.Handler;

    public JsonObject Server { get; } = new()
    {
        ["id"] = Text(Guild),
        ["name"] = "Test server",
        ["description"] = "A place to test",
        ["verification_level"] = 1,
        ["default_message_notifications"] = 1,
        ["explicit_content_filter"] = 2,
        ["preferred_locale"] = "en-US",
        ["afk_timeout"] = 300,
        ["premium_progress_bar_enabled"] = false,
        ["system_channel_flags"] = 0,
        ["system_channel_id"] = General,
        ["rules_channel_id"] = Rules,
        ["public_updates_channel_id"] = General,
        ["afk_channel_id"] = Lounge,
        ["safety_alerts_channel_id"] = null,
        ["icon"] = null,
        ["discovery_splash"] = null,
        ["features"] = new JsonArray("COMMUNITY"),
        ["incidents_data"] = null,
    };

    public JsonObject Widget { get; } = new() { ["enabled"] = false, ["channel_id"] = null };

    public JsonObject Welcome { get; } = new() { ["description"] = "Welcome", ["welcome_channels"] = new JsonArray() };

    public JsonObject Onboarding { get; } = new() { ["enabled"] = false, ["mode"] = 0, ["default_channel_ids"] = new JsonArray() };

    /// <summary>The bot's application.</summary>
    public JsonObject Application => _first.Application;

    /// <summary>The servers the bot is in.</summary>
    public JsonArray Servers => _first.Servers;

    /// <summary>Channels that one bot alone sees, by ID, with the ID of that bot.</summary>
    public Dictionary<string, ulong> SeenByOne { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, JsonArray> Lists { get; } = new(StringComparer.Ordinal);

    public Dictionary<ulong, JsonObject> Members { get; } = [];

    public Dictionary<ulong, JsonObject> Bans { get; } = [];

    /// <summary>The picture files on the CDN, by hash.</summary>
    public Dictionary<string, byte[]> Pictures { get; } = new(StringComparer.Ordinal);

    /// <summary>Changes an icon that is uploaded before it is kept, as when Discord encodes it anew; null drops it.</summary>
    public Func<byte[], byte[]?> Keep { get; set; } = bytes => bytes;

    /// <summary>Gives Discord's error code for a request it is to refuse, or null to answer it.</summary>
    public Func<FakeDiscordHandler.Recorded, int?>? Refuse { get; set; }

    /// <summary>The requests that change something, as "METHOD /path".</summary>
    public IReadOnlyList<string> Writes => _first.Writes;

    /// <summary>An ID as Discord sends it.</summary>
    /// <param name="id">The ID.</param>
    /// <returns>Its text.</returns>
    public static string Text(ulong id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>A channel.</summary>
    /// <param name="id">Its ID.</param>
    /// <param name="name">Its name.</param>
    /// <param name="type">Its kind.</param>
    /// <returns>The channel.</returns>
    public static JsonObject Channel(string id, string name, int type = 0)
        => new() { ["id"] = id, ["name"] = name, ["type"] = type, ["permission_overwrites"] = new JsonArray() };

    /// <summary>The variables a restore needs, with any others.</summary>
    /// <param name="others">More variables, without the server prefix when they are settings of the server.</param>
    /// <returns>Reads a variable.</returns>
    public static Func<string, string?> Environment(params (string Name, string? Value)[] others)
    {
        Dictionary<string, string?> variables = new(StringComparer.Ordinal)
        {
            ["CHORDLY_LIVE_GUILD_ID"] = Text(Guild),
            ["CHORDLY_DISCORD_TOKEN"] = FakeDiscordHandler.Token,
        };
        foreach (var (name, value) in others)
        {
            variables[name.StartsWith("CHORDLY_", StringComparison.Ordinal) ? name : LiveRestoreValues.Prefix + name] = value;
        }

        return name => variables.GetValueOrDefault(name);
    }

    /// <summary>The token of a bot with an ID, made up.</summary>
    /// <param name="id">The bot's user ID.</param>
    /// <returns>The token.</returns>
    public static string TokenOf(ulong id) => Convert.ToBase64String(Encoding.UTF8.GetBytes(Text(id))).TrimEnd('=') + ".abcdef.0123456789012345678901234567";

    /// <summary>Adds one more test bot to the server.</summary>
    /// <param name="id">Its user ID.</param>
    /// <returns>The bot; its token is that of <see cref="TokenOf"/>.</returns>
    public Account AddBot(ulong id)
    {
        Account account = new(id);
        account.Handler.Override = request => Answer(account, request);
        Lists[$"/applications/{id}/emojis"] = [];
        Lists[$"/applications/{id}/commands"] = [];
        Members[id] = new JsonObject { ["nick"] = null, ["avatar"] = null, ["banner"] = null, ["roles"] = new JsonArray() };
        _others[TokenOf(id)] = account;
        return account;
    }

    /// <summary>Runs a restore against this server, without waiting between rounds.</summary>
    /// <param name="others">Variables besides the two it needs.</param>
    /// <returns>What it did.</returns>
    public async Task<LiveRestored> RunAsync(params (string Name, string? Value)[] others)
    {
        using var http = new HttpClient(new Cdn(Pictures));
        return await LiveRestoreJob.RunAsync(Environment(others), token => (_others.GetValueOrDefault(token) ?? _first).Handler.CreateClient(), http, TimeSpan.Zero);
    }

    /// <summary>Puts an icon on the server.</summary>
    /// <param name="file">The file.</param>
    public void SetIcon(byte[] file)
    {
        var hash = string.Create(CultureInfo.InvariantCulture, $"hash{++_pictures}");
        Pictures[hash] = file;
        Server["icon"] = hash;
    }

    /// <summary>Answers one request.</summary>
    /// <param name="account">The bot that asks.</param>
    /// <param name="request">The request.</param>
    /// <returns>The answer.</returns>
    private HttpResponseMessage Answer(Account account, FakeDiscordHandler.Recorded request)
    {
        if (Refuse?.Invoke(request) is { } code)
        {
            return Response(HttpStatusCode.Forbidden, new JsonObject { ["code"] = code, ["message"] = "Refused for Test server " + Text(Guild) });
        }

        var path = request.PathAndQuery.Split('?')[0];
        var body = request.Body is null ? null : JsonNode.Parse(request.Body) as JsonObject;
        return Route(account, request.Method.Method, path, path.Split('/', StringSplitOptions.RemoveEmptyEntries), body)
            ?? Response(HttpStatusCode.NotFound, new JsonObject { ["code"] = 0, ["message"] = "404: Not Found" });
    }

    /// <summary>Does what a request asks.</summary>
    /// <param name="account">The bot that asks.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path.</param>
    /// <param name="segments">Its segments.</param>
    /// <param name="body">What was sent.</param>
    /// <returns>The answer, or null when there is nothing there.</returns>
    private HttpResponseMessage? Route(Account account, string method, string path, string[] segments, JsonObject? body)
    {
        var server = "/guilds/" + Text(Guild);
        if (method == "GET")
        {
            if (path == server + "/channels")
            {
                return Response(HttpStatusCode.OK, new JsonArray([.. Lists[path].Where(channel => Sees(account, (string?)channel!["id"])).Select(channel => channel!.DeepClone())]));
            }

            if (Lists.TryGetValue(path, out var list))
            {
                var wrapped = path.EndsWith("/soundboard-sounds", StringComparison.Ordinal) || (path.StartsWith("/applications/", StringComparison.Ordinal) && path.EndsWith("/emojis", StringComparison.Ordinal));
                return Response(HttpStatusCode.OK, wrapped ? new JsonObject { ["items"] = list.DeepClone() } : list);
            }

            if (path == "/users/@me/guilds")
            {
                return Response(HttpStatusCode.OK, account.Servers);
            }

            if (path == "/users/@me")
            {
                return Response(HttpStatusCode.OK, new JsonObject { ["id"] = Text(account.Id), ["username"] = "bot" });
            }
        }

        if (path == "/applications/@me")
        {
            return Merge(account.Application, body);
        }

        if (path == server)
        {
            return ChangeServer(body);
        }

        if (path == server + "/widget")
        {
            return Merge(Widget, body);
        }

        if (path == server + "/welcome-screen")
        {
            if (body?["enabled"] is { } on)
            {
                body.Remove("enabled");
                var features = (JsonArray)Server["features"]!;
                if ((bool)on)
                {
                    features.Add("WELCOME_SCREEN_ENABLED");
                }
                else
                {
                    features.Remove(features.First(feature => (string?)feature == "WELCOME_SCREEN_ENABLED"));
                }
            }

            return Merge(Welcome, body);
        }

        if (path == server + "/onboarding")
        {
            return Merge(Onboarding, body);
        }

        if (path == server + "/incident-actions")
        {
            Server["incidents_data"] = body!.DeepClone();
            return Response(HttpStatusCode.OK, body);
        }

        return segments switch
        {
            ["guilds", _, "members", var who] => MemberOf(account, who) is { } member ? Merge(member, body) : null,
            ["guilds", _, "members", var who, "roles", var role] when method == "DELETE" => Take((JsonArray)MemberOf(account, who)!["roles"]!, item => (string?)item == role),
            ["guilds", _, "bans", var user] => Ban(method, ulong.Parse(user, CultureInfo.InvariantCulture)),
            ["channels", var channel] => Sees(account, channel) ? ChannelRoute(method, channel) : null,
            ["channels", var channel, "permissions", var user] => Overwrite(method, channel, user, body),
            _ when method == "DELETE" && Lists.TryGetValue(path[..path.LastIndexOf('/')], out var list)
                => Take(list, item => (string?)(item!["id"] ?? item["code"] ?? item["sound_id"]) == segments[^1]),
            _ => null,
        };
    }

    /// <summary>Reads or changes the server, keeping the file of an icon that is sent.</summary>
    /// <param name="body">What was sent, or null for a read.</param>
    /// <returns>The server.</returns>
    private HttpResponseMessage ChangeServer(JsonObject? body)
    {
        if ((string?)body?["icon"] is { } data)
        {
            body.Remove("icon");
            if (Keep(Convert.FromBase64String(data[(data.IndexOf(',', StringComparison.Ordinal) + 1)..])) is { } file)
            {
                SetIcon(file);
            }
        }

        return Merge(Server, body);
    }

    /// <summary>The member a path names.</summary>
    /// <param name="account">The bot that asks.</param>
    /// <param name="who">An ID, or the bot itself.</param>
    /// <returns>The member, or null.</returns>
    private JsonObject? MemberOf(Account account, string who) => Members.GetValueOrDefault(who == "@me" ? account.Id : ulong.Parse(who, CultureInfo.InvariantCulture));

    /// <summary>Whether a bot sees a channel. Discord leaves one that it does not see out of the bot's list.</summary>
    /// <param name="account">The bot.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <returns>False when the channel is another bot's alone.</returns>
    private bool Sees(Account account, string? channel) => channel is null || !SeenByOne.TryGetValue(channel, out var only) || only == account.Id;

    /// <summary>Reads or lifts a ban.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="user">ID of the user.</param>
    /// <returns>The answer, or null when the user is not banned.</returns>
    private HttpResponseMessage? Ban(string method, ulong user)
        => !Bans.TryGetValue(user, out var ban) ? null
            : method == "DELETE" && Bans.Remove(user) ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : Response(HttpStatusCode.OK, ban);

    /// <summary>Reads or deletes a channel.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="id">ID of the channel.</param>
    /// <returns>The answer, or null when it is not there.</returns>
    private HttpResponseMessage? ChannelRoute(string method, string id)
    {
        var channels = Lists[$"/guilds/{Guild}/channels"];
        return channels.FirstOrDefault(channel => (string?)channel!["id"] == id) is not { } found ? null
            : method == "DELETE" ? Take(channels, channel => channel == found)
            : Response(HttpStatusCode.OK, found);
    }

    /// <summary>Sets or removes a permission overwrite.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="user">ID of who it is for.</param>
    /// <param name="body">What was sent.</param>
    /// <returns>The answer.</returns>
    private HttpResponseMessage Overwrite(string method, string channel, string user, JsonObject? body)
    {
        var found = Lists[$"/guilds/{Guild}/channels"].First(each => (string?)each!["id"] == channel)!;
        var overwrites = (JsonArray)found["permission_overwrites"]!;
        if (overwrites.FirstOrDefault(each => (string?)each!["id"] == user) is { } old)
        {
            overwrites.Remove(old);
        }

        if (method == "PUT")
        {
            var added = (JsonObject)body!.DeepClone();
            added["id"] = user;
            overwrites.Add((JsonNode)added);
        }

        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    /// <summary>Removes the items that match.</summary>
    /// <param name="list">The list.</param>
    /// <param name="match">Which to remove.</param>
    /// <returns>An empty answer, or a 404 when none matched.</returns>
    private static HttpResponseMessage Take(JsonArray list, Func<JsonNode?, bool> match)
    {
        var found = list.Where(match).ToList();
        foreach (var item in found)
        {
            list.Remove(item);
        }

        return found.Count > 0
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : Response(HttpStatusCode.NotFound, new JsonObject { ["code"] = 0, ["message"] = "404: Not Found" });
    }

    /// <summary>Writes the sent fields into what is kept, and answers with it.</summary>
    /// <param name="kept">What the server has.</param>
    /// <param name="body">What was sent, or null for a read.</param>
    /// <returns>The answer.</returns>
    private static HttpResponseMessage Merge(JsonObject kept, JsonObject? body)
    {
        foreach (var (name, value) in body ?? [])
        {
            kept[name] = value?.DeepClone();
        }

        return Response(HttpStatusCode.OK, kept);
    }

    /// <summary>A JSON answer.</summary>
    /// <param name="status">Its status.</param>
    /// <param name="json">Its body.</param>
    /// <returns>The answer.</returns>
    private static HttpResponseMessage Response(HttpStatusCode status, JsonNode json)
        => new(status) { Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json") };

    /// <summary>A test bot, and what is its own and not the server's.</summary>
    /// <param name="id">Its user ID.</param>
    internal sealed class Account(ulong id)
    {
        /// <summary>Its user ID.</summary>
        public ulong Id => id;

        /// <summary>What it asked.</summary>
        public FakeDiscordHandler Handler { get; } = new();

        /// <summary>Its application; 1 is a flag no edit changes.</summary>
        public JsonObject Application { get; } = new() { ["id"] = Text(id), ["flags"] = (1 << 15) | (1 << 19) | 1 };

        /// <summary>The servers it is in.</summary>
        public JsonArray Servers { get; } = [new JsonObject { ["id"] = Text(Guild), ["name"] = "Test server" }];

        /// <summary>Its requests that change something, as "METHOD /path".</summary>
        public IReadOnlyList<string> Writes => [.. Handler.Requests.Where(request => request.Method != HttpMethod.Get).Select(request => $"{request.Method} {request.PathAndQuery}")];
    }

    /// <summary>Serves the pictures, as Discord's CDN does.</summary>
    /// <param name="pictures">The files by hash.</param>
    private sealed class Cdn(Dictionary<string, byte[]> pictures) : HttpMessageHandler
    {
        /// <summary>Answers with a picture.</summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">Not used.</param>
        /// <returns>The file, or a 404.</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var hash = Path.GetFileNameWithoutExtension(request.RequestUri!.AbsolutePath);
            return Task.FromResult(pictures.TryGetValue(hash, out var file)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
