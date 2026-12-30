using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Chordly.Tests.Support;
using NetCord;

namespace Chordly.Tests.Live;

/// <content>Channels, threads, messages, reactions, invites and stages.</content>
internal sealed partial class LiveMembersFake
{
    private JsonObject MakeChannel(JsonObject body)
    {
        var id = NextId();
        var channel = Parse((int)body["type"]! == 15
            ? FakeDiscordHandler.ForumJson(Number(id), (string)body["name"]!)
            : FakeDiscordHandler.ChannelJson(Number(id), (int)body["type"]!, Number(Guild), (string)body["name"]!, body["parent_id"] is { } parent ? Number(parent.ToString()) : null));
        _channels[id] = channel;
        return channel.DeepClone().AsObject();
    }

    private JsonObject MakeThread(string by, string parent, JsonObject body)
    {
        var id = NextId();
        var thread = Parse(FakeDiscordHandler.ThreadJson(Number(id), Number(parent), (string)body["name"]!));
        thread["type"] = (int?)body["type"] ?? 11;
        thread["owner_id"] = by;
        _channels[id] = thread;
        _threadMembers[id] = [by];
        return thread.DeepClone().AsObject();
    }

    private HttpResponseMessage? OnChannel(string by, string method, string[] path, JsonNode? body)
    {
        if (!_channels.TryGetValue(path[1], out var channel))
        {
            return Error(10003);
        }

        var may = In(path[1], by);
        var isThread = channel["thread_metadata"] is not null;
        if (!may.HasFlag(Permissions.ViewChannel)
            || ((int)channel["type"]! == 12 && !may.HasFlag(Permissions.ManageThreads) && !_threadMembers[path[1]].Contains(by)))
        {
            return Denied(50001);
        }

        if (path.Length == 2)
        {
            return ChangeChannel(method, channel, isThread, may, body);
        }

        switch (method, path[2])
        {
            case (_, "permissions"):
                return OnOverwrite(method, path, channel, may, body);
            case (_, "messages"):
                return OnMessage(by, method, path, isThread, may, body);
            case (_, "polls"):
                return may.HasFlag(Permissions.ReadMessageHistory) ? Json(_messages[path[3]].DeepClone()) : Denied(50001);
            case (_, "thread-members"):
                return OnThreadMember(by, method, path, channel, may);
            case (_, "threads"):
                return OnThreads(by, method, path, channel, may, body);
            case ("PUT", "voice-status"):
                return may.HasFlag(Permissions.SetVoiceChannelStatus) && (_voice == path[1] || may.HasFlag(Permissions.ManageChannels)) ? Done() : Denied();
            case ("PUT", "pins"):
                return Pin(may);
            case ("GET", "invites"):
                return may.HasFlag(Permissions.ManageChannels)
                    ? List(_invites.Keys.Where(code => _inviteChannels[code] == path[1]).Select(code => Parse(FakeDiscordHandler.InviteJson(code, Number(path[1])))))
                    : Denied();
            case ("POST", "invites"):
                return may.HasFlag(Permissions.CreateInstantInvite) ? MakeInvite(by, path[1], body) : Denied();
            case ("POST", "webhooks"):
                return may.HasFlag(Permissions.ManageWebhooks) ? Json(Parse(FakeDiscordHandler.WebhookJson(Number(NextId()), Number(path[1]), (string)body!["name"]!))) : Denied();
            case ("POST", "followers"):
                return In(body!["webhook_channel_id"]!.ToString(), by).HasFlag(Permissions.ManageWebhooks)
                    ? Json(new JsonObject { ["channel_id"] = path[1], ["webhook_id"] = NextId() })
                    : Denied();
            default:
                return null;
        }
    }

    private HttpResponseMessage ChangeChannel(string method, JsonObject channel, bool isThread, Permissions may, JsonNode? body)
    {
        if (method == "GET")
        {
            return Json(channel.DeepClone());
        }

        // Without Connect, Discord takes Manage Channels away on a voice or stage channel as well.
        if (isThread && method == "PATCH" && !may.HasFlag(Permissions.SendMessagesInThreads))
        {
            return Denied(50001);
        }

        var needs = isThread ? Permissions.ManageThreads : (int)channel["type"]! is 2 or 13 ? Permissions.ManageChannels | Permissions.Connect : Permissions.ManageChannels;
        if (!may.HasFlag(needs))
        {
            return Denied();
        }

        var id = (string)channel["id"]!;
        if (method == "DELETE")
        {
            _channels.Remove(id);
            foreach (var thread in _channels.Values.Where(thread => thread["thread_metadata"] is not null && (string?)thread["parent_id"] == id).ToList())
            {
                _channels.Remove((string)thread["id"]!);
            }

            return Json(channel.DeepClone());
        }

        foreach (var (name, value) in body!.AsObject())
        {
            if (name == "archived")
            {
                channel["thread_metadata"]![name] = value?.DeepClone();
            }
            else
            {
                channel[name] = value?.DeepClone();
            }
        }

        return Json(channel.DeepClone());
    }

    private HttpResponseMessage OnOverwrite(string method, string[] path, JsonObject channel, Permissions may, JsonNode? body)
    {
        if (method == "GET")
        {
            return Json(new JsonObject { ["permissions"] = ((ulong)In(path[1], path[4])).ToString(CultureInfo.InvariantCulture) });
        }

        if (!may.HasFlag(Permissions.ManageRoles))
        {
            return Denied();
        }

        var others = channel["permission_overwrites"]!.AsArray().Where(overwrite => overwrite!["id"]!.ToString() != path[3]).Select(overwrite => overwrite!.DeepClone()).ToList();
        var found = others.Count != channel["permission_overwrites"]!.AsArray().Count;
        if (method == "PUT")
        {
            var allow = (Permissions)Number(body!["allow"]?.ToString() ?? "0");
            var deny = (Permissions)Number(body["deny"]?.ToString() ?? "0");
            if (((allow | deny) & ~may) != 0 || ((allow | deny) & Permissions.ManageRoles) != 0)
            {
                return Denied(); // only what the bot has itself, and Manage Roles is for administrators
            }

            others.Add(new JsonObject { ["id"] = path[3], ["type"] = (int)body["type"]!, ["allow"] = ((ulong)allow).ToString(CultureInfo.InvariantCulture), ["deny"] = ((ulong)deny).ToString(CultureInfo.InvariantCulture) });
            Log(13, path[1], Reason);
        }
        else if (!found)
        {
            return Error(10009);
        }

        channel["permission_overwrites"] = new JsonArray([.. others]);
        return Done();
    }

    private HttpResponseMessage? OnMessage(string by, string method, string[] path, bool isThread, Permissions may, JsonNode? body)
    {
        if (path.Length == 3)
        {
            return method == "GET" ? List(_messages.Values.Where(message => may.HasFlag(Permissions.ReadMessageHistory) && (string?)message["channel_id"] == path[1])) : Post(by, path[1], isThread, may, body!.AsObject());
        }

        if (!_messages.TryGetValue(path[3], out var found))
        {
            return path[3] == "pins" && method == "PUT" ? Pin(may) : Error(10008);
        }

        if (path.Length > 4)
        {
            return path[4] == "crosspost"
                ? !may.HasFlag(Permissions.ReadMessageHistory) ? Denied(50001) : may.HasFlag(Permissions.SendMessages | Permissions.ManageMessages) ? Json(found.DeepClone()) : Denied()
                : OnReaction(by, method, path, may);
        }

        var own = (string?)found["author"]!["id"] == by;
        switch (method)
        {
            case "GET":
                return may.HasFlag(Permissions.ReadMessageHistory) ? Json(found.DeepClone()) : Denied(50001);
            case "DELETE":
                return own || may.HasFlag(Permissions.ManageMessages) ? Done() : Denied();
            default:
                return own ? Json(found.DeepClone()) : Error(50005, HttpStatusCode.Forbidden);
        }
    }

    private HttpResponseMessage Post(string by, string channel, bool isThread, Permissions may, JsonObject body)
    {
        var needs = (isThread ? Permissions.SendMessagesInThreads : Permissions.SendMessages)
            | (body["embeds"] is JsonArray { Count: > 0 } ? Permissions.EmbedLinks : 0)
            | (body["poll"] is not null ? Permissions.SendPolls : 0);
        if ((by == Member && !may.HasFlag(needs)) || IsTimedOut(by))
        {
            return Denied();
        }

        // The server's rules are not looked at: Discord applies them to people only.
        return Json(Keep(channel, (string?)body["content"] ?? string.Empty, by, 0));
    }

    private static HttpResponseMessage Pin(Permissions may)
        => !may.HasFlag(Permissions.ReadMessageHistory) ? Denied(50001) : may.HasFlag(Permissions.PinMessages) ? Done() : Denied();

    private JsonObject Keep(string channel, string content, string by, int type)
    {
        var id = NextId();
        _messages[id] = Parse(FakeDiscordHandler.MessageJson(Number(id), Number(channel), content, by == Bot ? "test-bot" : "member-bot", Number(by), type: type));
        return _messages[id].DeepClone().AsObject();
    }

    private HttpResponseMessage OnReaction(string by, string method, string[] path, Permissions may)
    {
        if (path.Length == 5)
        {
            foreach (var key in _reactions.Keys.Where(key => key.Message == path[3]).ToList())
            {
                _reactions.Remove(key);
            }

            return Done();
        }

        var which = (path[3], Uri.UnescapeDataString(path[5]));
        var users = _reactions.GetValueOrDefault(which) ?? [];
        switch (method)
        {
            case "GET":
                return List(users.Select(user => Account(user, user == Bot ? "test-bot" : "member-bot")));
            case "PUT":
                if (!may.HasFlag(Permissions.ReadMessageHistory) || (users.Count == 0 && !may.HasFlag(Permissions.AddReactions)))
                {
                    return Denied();
                }

                users.Add(by);
                _reactions[which] = users;
                return Done();
            default:
                if (!may.HasFlag(Permissions.ManageMessages))
                {
                    return Denied();
                }

                if (path.Length == 6)
                {
                    users.Clear();
                }
                else
                {
                    users.Remove(path[6]);
                }

                return Done();
        }
    }

    private HttpResponseMessage OnThreadMember(string by, string method, string[] path, JsonObject thread, Permissions may)
    {
        var members = _threadMembers[path[1]];
        if (method == "GET")
        {
            return Json(new JsonArray([.. members.Select(user => (JsonNode)new JsonObject { ["id"] = path[1], ["user_id"] = user, ["join_timestamp"] = "2026-12-14T12:00:00.000000+00:00", ["flags"] = 0 })]));
        }

        var self = path[3] == "@me";
        var startedPrivate = (int)thread["type"]! == 12 && (string?)thread["owner_id"] == by;
        if (!self && !may.HasFlag(method == "PUT" ? Permissions.SendMessagesInThreads : Permissions.ManageThreads) && !(method == "DELETE" && startedPrivate))
        {
            return Denied();
        }

        _ = method == "PUT" ? members.Add(self ? by : path[3]) : members.Remove(self ? by : path[3]);
        return Done();
    }

    private HttpResponseMessage OnThreads(string by, string method, string[] path, JsonObject channel, Permissions may, JsonNode? body)
    {
        if (method == "GET")
        {
            var wantsPrivate = path[4] == "private";
            return may.HasFlag(Permissions.ReadMessageHistory | (wantsPrivate ? Permissions.ManageThreads : 0))
                ? Json(new JsonObject
                {
                    ["threads"] = new JsonArray([.. _channels.Values
                        .Where(thread => (string?)thread["parent_id"] == path[1] && thread["thread_metadata"] is { } data && (bool)data["archived"]! && ((int)thread["type"]! == 12) == wantsPrivate)
                        .Select(thread => thread.DeepClone())]),
                    ["members"] = new JsonArray(),
                    ["has_more"] = false,
                })
                : Denied();
        }

        var isForum = (int)channel["type"]! == 15;
        var needs = isForum ? Permissions.SendMessages : (int?)body!["type"] == 12 ? Permissions.CreatePrivateThreads : Permissions.CreatePublicThreads;
        if (!may.HasFlag(needs))
        {
            return Denied();
        }

        var made = MakeThread(by, path[1], body!.AsObject());
        if (isForum)
        {
            made["message"] = Keep((string)made["id"]!, "a post", by, 0);
        }

        return Json(made);
    }

    private HttpResponseMessage MakeInvite(string by, string channel, JsonNode? body)
    {
        var code = string.Create(CultureInfo.InvariantCulture, $"{InviteCodes}{_invites.Count}");
        _invites[code] = [.. (body is null ? [Bot] : (string[])[])];
        _inviters[code] = by;
        _inviteChannels[code] = channel;
        return Json(Parse(FakeDiscordHandler.InviteJson(code, Number(channel))));
    }

    private HttpResponseMessage OnInvite(string by, FakeDiscordHandler.Recorded request, string[] path, JsonNode? body)
    {
        if (!_invites.TryGetValue(path[1], out var users))
        {
            return Error(10006);
        }

        if (path.Length == 2)
        {
            if (request.Method == HttpMethod.Get)
            {
                // One that is for some people only is not shown to anybody else.
                if (users.Count > 0 && !users.Contains(by) && _inviters[path[1]] != by)
                {
                    return Denied();
                }

                return Json(Parse(FakeDiscordHandler.InviteJson(path[1], Number(_inviteChannels[path[1]]))));
            }

            // One that is for some people only is not the channel's to manage any more.
            var isAllowed = OnServer(by).HasFlag(Permissions.ManageGuild) || (users.Count == 0 && In(_inviteChannels[path[1]], by).HasFlag(Permissions.ManageChannels));
            return isAllowed && _invites.Remove(path[1])
                ? Json(Parse(FakeDiscordHandler.InviteJson(path[1], Number(_inviteChannels[path[1]]))))
                : users.Count == 0 ? Error(10006, HttpStatusCode.NotFound) : Denied();
        }

        if (_inviters[path[1]] != by && !OnServer(by).HasFlag(Permissions.ManageGuild))
        {
            return Denied();
        }

        if (request.Method == HttpMethod.Get)
        {
            return path[^1] == "job-status"
                ? Error(10124)
                : new(HttpStatusCode.OK) { Content = new StringContent("user_id\n" + string.Join('\n', users) + "\n", Encoding.UTF8, "text/csv") };
        }

        if (path.Length == 4 && path[3] is not ("bulk-add" or "bulk-delete"))
        {
            _ = request.Method == HttpMethod.Put ? users.Add(path[3]) : users.Remove(path[3]);
            return Done();
        }

        var named = Ids().Matches(request.Body!).Select(id => id.Value).ToHashSet();
        if (path[^1] == "bulk-delete")
        {
            users.ExceptWith(named);
        }
        else
        {
            if (path[^1] != "bulk-add")
            {
                users.Clear();
            }

            users.UnionWith(named);
        }

        return Done();
    }

    private HttpResponseMessage OnStage(string by, string method, string[] path, JsonNode? body)
    {
        var channel = path.Length > 1 ? path[1] : body!["channel_id"]!.ToString();
        if (method == "GET")
        {
            return _stages.TryGetValue(channel, out var live) ? Json(live.DeepClone()) : Error(10067);
        }

        if (!In(channel, by).HasFlag(Permissions.Connect))
        {
            return Denied(50001);
        }

        if (!In(channel, by).HasFlag(Permissions.ManageChannels | Permissions.MuteUsers | Permissions.MoveUsers))
        {
            return Denied();
        }

        if (method == "DELETE")
        {
            _stages.Remove(channel);
            return Done();
        }

        _stages[channel] = new JsonObject
        {
            ["id"] = NextId(),
            ["guild_id"] = Guild,
            ["channel_id"] = channel,
            ["topic"] = body!["topic"]!.ToString(),
            ["privacy_level"] = 2,
            ["discoverable_disabled"] = false,
            ["guild_scheduled_event_id"] = null,
        };
        return Json(_stages[channel].DeepClone());
    }
}
