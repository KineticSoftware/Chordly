using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Access;

/// <summary>
/// Stands between the client and Discord and refuses any request outside the <see cref="AccessPolicy"/>. Every tool sends through
/// it, so one added later is covered too. What it cannot place, it refuses (R-115, R-116).
/// </summary>
/// <param name="inner">Sends the requests that are allowed.</param>
/// <param name="policy">The limits.</param>
internal sealed class GuardedRequestHandler(IRestRequestHandler inner, AccessPolicy policy) : IRestRequestHandler
{
    private const string ServerRefused = "That is outside the servers in CHORDLY_ALLOWED_GUILD_IDS, so nothing was sent to it.";

    private const string DirectRefused = "Direct messages are not allowed here (CHORDLY_DIRECT_MESSAGES), so nothing was sent.";

    private const string Unplaced = "Chordly cannot tell which server this request acts on, so it was not sent while CHORDLY_ALLOWED_GUILD_IDS is set.";

    private const string InvitePath = "invites/";

    /// <summary>How many look-ups are remembered before the memory is cleared.</summary>
    private const int MaxRemembered = 10_000;

    /// <summary>A check that let its request through, so that one answered from memory costs nothing.</summary>
    private static readonly Task<HttpResponseMessage?> Allowed = Task.FromResult<HttpResponseMessage?>(null);

    // A channel, webhook or invite never moves to another server, so what was looked up stays true.
    private readonly ConcurrentDictionary<string, Owner> _owners = new(StringComparer.Ordinal);

    /// <summary>Where a looked-up thing lives: a server, or a direct message with a user.</summary>
    /// <param name="Guild">The server, or null.</param>
    /// <param name="Direct">True for a direct message or group.</param>
    /// <param name="User">The other user of a direct message.</param>
    private sealed record Owner(GuildId? Guild, bool Direct = false, UserId? User = null);

    /// <summary>Puts the guard in front of a handler, unless nothing is limited.</summary>
    /// <param name="inner">Sends the requests.</param>
    /// <param name="policy">The limits.</param>
    /// <returns>The handler to use.</returns>
    public static IRestRequestHandler Wrap(IRestRequestHandler inner, AccessPolicy policy)
        => policy.Restricts ? new GuardedRequestHandler(inner, policy) : inner;

    /// <inheritdoc />
    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        Task<HttpResponseMessage?> check;
        try
        {
            check = CheckAsync(request, cancellationToken);
        }
        catch (McpException refused)
        {
            // A refusal comes back through the task, as callers of an asynchronous method expect.
            return Task.FromException<HttpResponseMessage>(refused);
        }

        return check.IsCompletedSuccessfully && check.Result is null
            ? inner.SendAsync(request, cancellationToken)
            : SendWhenCheckedAsync(check, request, cancellationToken);
    }

    /// <inheritdoc />
    public void AddDefaultHeader(string name, IEnumerable<string> values) => inner.AddDefaultHeader(name, values);

    /// <inheritdoc />
    public void Dispose() => inner.Dispose();

    /// <summary>Sends a request once its check has finished, unless the check failed or has an answer of its own.</summary>
    /// <param name="check">The check.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    private async Task<HttpResponseMessage> SendWhenCheckedAsync(Task<HttpResponseMessage?> check, HttpRequestMessage request, CancellationToken cancellationToken)
        => await check ?? await inner.SendAsync(request, cancellationToken);

    /// <summary>Checks one request.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null to send the request, or Discord's answer to a look-up that failed, so the caller sees why.</returns>
    /// <exception cref="McpException">The request is outside the limits.</exception>
    private Task<HttpResponseMessage?> CheckAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // The connection reads the same property to send the request, and the address keeps it.
        var address = request.Address();
        var pathAndQuery = address.PathAndQuery;
        var (start, length) = DiscordRoute.PathIn(pathAndQuery).GetOffsetAndLength(pathAndQuery.Length);
        var path = pathAndQuery.AsSpan(start, length);
        var route = DiscordRoute.Classify(request.Method, path);

        switch (route.Target)
        {
            case RouteTarget.BotWide:
                return Allowed;

            case RouteTarget.Server:
                RequireServer(new GuildId(route.Id));
                return Allowed;

            case RouteTarget.Channel when route.BodyChannel is null:
                return CheckChannelAsync(new ChannelId(route.Id), address, start, cancellationToken);

            case RouteTarget.Channel:
                return CheckBothAsync(CheckChannelAsync(new ChannelId(route.Id), address, start, cancellationToken), request, route.BodyChannel, start, cancellationToken);

            case RouteTarget.ChannelInBody:
                return CheckBodyChannelAsync(request, route.BodyChannel ?? throw new McpException(Unplaced), start, cancellationToken);

            case RouteTarget.NewDirectMessage:
                return CheckNewDirectMessageAsync(request, cancellationToken);

            // The rest only matter when servers are limited.
            case RouteTarget.Webhook when policy.LimitsServers:
                var webhook = CheckOwnerAsync(address, start, path[..route.LookUpLength], static json => new Owner(GuildOf(json, "guild_id")), cancellationToken);
                return route.BodyChannel is null ? webhook : CheckBothAsync(webhook, request, route.BodyChannel, start, cancellationToken);

            case RouteTarget.Invite when policy.LimitsServers:
                return CheckOwnerAsync(address, start, path[..route.LookUpLength], static json => new Owner(GuildOf(json, "guild_id") ?? GuildOf(Child(json, "guild"), "id")), cancellationToken);

            case RouteTarget.Entitlement when policy.LimitsServers:
                return CheckOwnerAsync(
                    address,
                    start,
                    path[..route.LookUpLength],
                    static json => new Owner(GuildOf(json, "guild_id"), Direct: GuildOf(json, "guild_id") is null),
                    cancellationToken,
                    userOwnedIsFine: true);

            case RouteTarget.EntitlementList when policy.LimitsServers:
                RequireServer(new GuildId(QueryId(pathAndQuery.AsSpan(start + length), "guild_id")
                    ?? throw new McpException("With CHORDLY_ALLOWED_GUILD_IDS set, entitlements can only be listed for one server: give its guildId.")));
                return Allowed;

            case RouteTarget.NewEntitlement when policy.LimitsServers:
                return CheckNewEntitlementAsync(request, cancellationToken);

            case RouteTarget.Unknown when policy.LimitsServers:
                throw new McpException(Unplaced);

            default:
                return Allowed;
        }
    }

    /// <summary>Refuses a server that is not on the list.</summary>
    /// <param name="guildId">The server.</param>
    /// <exception cref="McpException">The server is not allowed.</exception>
    private void RequireServer(GuildId guildId)
    {
        if (!policy.AllowsServer(guildId))
        {
            throw new McpException(ServerRefused);
        }
    }

    /// <summary>Checks a channel, which may be a direct message.</summary>
    /// <param name="channelId">The channel.</param>
    /// <param name="address">The address of the request being checked.</param>
    /// <param name="pathStart">Where the path after the API version starts in it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed, or Discord's answer when the look-up failed.</returns>
    private Task<HttpResponseMessage?> CheckChannelAsync(ChannelId channelId, Uri address, int pathStart, CancellationToken cancellationToken)
    {
        // Formatted by hand: an interpolated write boxes the number until the method is optimised.
        const string Prefix = "channels/";
        Span<char> path = stackalloc char["channels/18446744073709551615".Length];
        Prefix.CopyTo(path);
        channelId.TryFormat(path[Prefix.Length..], out var digits, default, CultureInfo.InvariantCulture);
        return CheckOwnerAsync(
            address,
            pathStart,
            path[..(Prefix.Length + digits)],
            static json =>
            {
                // Type 1 is a direct message, type 3 a group.
                var type = json.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : -1;
                if (type is not (1 or 3))
                {
                    return new Owner(GuildOf(json, "guild_id"));
                }

                UserId? user = type == 1 && json.TryGetProperty("recipients", out var people) && people.ValueKind == JsonValueKind.Array && people.GetArrayLength() == 1
                    && IdOf(people[0], "id") is { } person
                    ? new UserId(person)
                    : null;
                return new Owner(null, Direct: true, user);
            },
            cancellationToken);
    }

    /// <summary>Finishes one check, then checks the channel the request names in its body.</summary>
    /// <param name="first">The check of what the path names.</param>
    /// <param name="request">The request.</param>
    /// <param name="field">The body field.</param>
    /// <param name="pathStart">Where the path after the API version starts in the address.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed, or Discord's answer when a look-up failed.</returns>
    private async Task<HttpResponseMessage?> CheckBothAsync(Task<HttpResponseMessage?> first, HttpRequestMessage request, string field, int pathStart, CancellationToken cancellationToken)
        => await first ?? await CheckBodyChannelAsync(request, field, pathStart, cancellationToken);

    /// <summary>Checks the channel a request names in its body, if it names one.</summary>
    /// <param name="request">The request.</param>
    /// <param name="field">The body field.</param>
    /// <param name="pathStart">Where the path after the API version starts in the address.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed, or Discord's answer when the look-up failed.</returns>
    /// <exception cref="McpException">The body cannot be read.</exception>
    private async Task<HttpResponseMessage?> CheckBodyChannelAsync(HttpRequestMessage request, string field, int pathStart, CancellationToken cancellationToken)
    {
        ulong? channel;
        using (var body = await RequestJson.ReadAsync(request, cancellationToken) ?? throw new McpException(Unplaced))
        {
            var (within, name) = field == "message_reference" ? (field, "channel_id") : (null, field);
            if (!body.TryFindId(within, name, out channel))
            {
                throw new McpException(Unplaced);
            }
        }

        return channel is { } id ? await CheckChannelAsync(new ChannelId(id), request.Address(), pathStart, cancellationToken) : null;
    }

    /// <summary>Checks who a new direct message is with.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed.</returns>
    /// <exception cref="McpException">That user may not be messaged.</exception>
    private async Task<HttpResponseMessage?> CheckNewDirectMessageAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ulong? recipient = null;
        using (var body = await RequestJson.ReadAsync(request, cancellationToken))
        {
            body?.TryFindId(null, "recipient_id", out recipient);
        }

        return policy.AllowsDirectMessage(recipient is { } user ? new UserId(user) : null) ? null : throw new McpException(DirectRefused);
    }

    /// <summary>Checks who a new test entitlement is for.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed.</returns>
    /// <exception cref="McpException">It is for a server that is not listed.</exception>
    private async Task<HttpResponseMessage?> CheckNewEntitlementAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var body = await RequestJson.ReadAsync(request, cancellationToken);

        // owner_type 1 is a server, 2 a user.
        if (body is not null && body.TryFindId(null, "owner_type", out var type) && type == 1)
        {
            body.TryFindId(null, "owner_id", out var owner);
            RequireServer(new GuildId(owner ?? throw new McpException(Unplaced)));
        }

        return null;
    }

    /// <summary>Checks who something belongs to, from memory when it has been looked up before.</summary>
    /// <param name="address">The address of the request being checked.</param>
    /// <param name="pathStart">Where the path after the API version starts in it.</param>
    /// <param name="path">What to read, such as <c>channels/1</c>.</param>
    /// <param name="read">Takes the owner from Discord's answer.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="userOwnedIsFine">True when something that belongs to a user rather than a server is allowed.</param>
    /// <returns>Null when allowed, or Discord's answer when the look-up failed.</returns>
    private Task<HttpResponseMessage?> CheckOwnerAsync(Uri address, int pathStart, ReadOnlySpan<char> path, Func<JsonElement, Owner> read, CancellationToken cancellationToken, bool userOwnedIsFine = false)
    {
        // Found by the characters themselves, so that no key has to be built for what is already known.
        if (_owners.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(path, out var owner))
        {
            Judge(owner, userOwnedIsFine);
            return Allowed;
        }

        var apiRoot = string.Concat(address.GetLeftPart(UriPartial.Authority), address.PathAndQuery.AsSpan(0, pathStart));
        return LookUpAsync(apiRoot, path.ToString(), read, userOwnedIsFine, cancellationToken);
    }

    /// <summary>Reads who something belongs to from Discord, remembers it and checks it.</summary>
    /// <param name="apiRoot">The API root.</param>
    /// <param name="path">What to read.</param>
    /// <param name="read">Takes the owner from Discord's answer.</param>
    /// <param name="userOwnedIsFine">True when something that belongs to a user rather than a server is allowed.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed, or Discord's answer when the look-up failed.</returns>
    private async Task<HttpResponseMessage?> LookUpAsync(string apiRoot, string path, Func<JsonElement, Owner> read, bool userOwnedIsFine, CancellationToken cancellationToken)
    {
        using var lookup = new HttpRequestMessage(HttpMethod.Get, apiRoot + path);
        var response = await inner.SendAsync(lookup, cancellationToken);
        Owner owner;
        if (response.IsSuccessStatusCode)
        {
            using (response)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                owner = read(json.RootElement);
            }
        }
        else if (response.StatusCode == HttpStatusCode.Forbidden && path.StartsWith(InvitePath, StringComparison.Ordinal))
        {
            var (guild, limited) = await FindInviteAsync(apiRoot, path[InvitePath.Length..], cancellationToken);
            if (guild is null)
            {
                return await RelayAsync(limited ?? response, cancellationToken);
            }

            owner = new Owner(guild);
        }
        else
        {
            return await RelayAsync(response, cancellationToken);
        }

        if (_owners.Count >= MaxRemembered)
        {
            _owners.Clear();
        }

        _owners[path] = owner;
        Judge(owner, userOwnedIsFine);
        return null;
    }

    /// <summary>
    /// Looks for an invite in the lists of the allowed servers. Discord does not show one that is for some people only to a bot that
    /// neither made it nor is one of them, though the bot may delete it (finding F-062).
    /// </summary>
    /// <param name="apiRoot">The API root.</param>
    /// <param name="code">The invite's code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The server it belongs to, or null when it is in no list the bot may read. Then also Discord's answer when it was asked for a
    /// list too often, so that the request is tried again instead of being told it lacks a permission.
    /// </returns>
    private async Task<(GuildId? Guild, HttpResponseMessage? Limited)> FindInviteAsync(string apiRoot, string code, CancellationToken cancellationToken)
    {
        HttpResponseMessage? limited = null;
        foreach (var guild in policy.ListedServers)
        {
            using var lookup = new HttpRequestMessage(HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"{apiRoot}guilds/{guild}/invites"));
            var answer = await inner.SendAsync(lookup, cancellationToken);
            if (answer.StatusCode == HttpStatusCode.TooManyRequests)
            {
                limited = answer;
                continue;
            }

            using var response = answer;
            if (!response.IsSuccessStatusCode)
            {
                continue;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            foreach (var invite in json.RootElement.EnumerateArray())
            {
                if (invite.TryGetProperty("code", out var listed) && listed.ValueEquals(code))
                {
                    return (guild, null);
                }
            }
        }

        return (null, limited);
    }

    /// <summary>Refuses an owner that is outside the limits.</summary>
    /// <param name="owner">Who it belongs to.</param>
    /// <param name="userOwnedIsFine">True when something that belongs to a user rather than a server is allowed.</param>
    /// <exception cref="McpException">It is outside the limits, or belongs to no one Chordly can name.</exception>
    private void Judge(Owner owner, bool userOwnedIsFine)
    {
        if (owner.Guild is { } guild)
        {
            RequireServer(guild);
        }
        else if (owner.Direct)
        {
            if (!userOwnedIsFine && !policy.AllowsDirectMessage(owner.User))
            {
                throw new McpException(DirectRefused);
            }
        }
        else if (policy.LimitsServers)
        {
            throw new McpException(Unplaced);
        }
    }

    /// <summary>
    /// Discord's answer to a failed look-up, for the request that was waiting on it. Only a rate limit keeps its headers: the
    /// others describe the look-up's route, not the request's.
    /// </summary>
    /// <param name="response">The answer to the look-up.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer to hand back.</returns>
    private static async Task<HttpResponseMessage> RelayAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return response;
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(response.StatusCode) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>A property of a JSON object.</summary>
    /// <param name="json">The object.</param>
    /// <param name="name">The property.</param>
    /// <returns>The value, or null when there is none.</returns>
    private static JsonElement? Child(JsonElement? json, string name)
        => json is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var child) ? child : null;

    /// <summary>A property that holds an ID, as text or a number.</summary>
    /// <param name="json">The object.</param>
    /// <param name="name">The property.</param>
    /// <returns>The ID, or null.</returns>
    private static ulong? IdOf(JsonElement? json, string name)
    {
        if (Child(json, name) is not { } value)
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => ulong.TryParse(value.GetString(), out var text) ? text : null,
            JsonValueKind.Number => value.TryGetUInt64(out var number) ? number : null,
            _ => null,
        };
    }

    /// <summary>A property that holds a server's ID.</summary>
    /// <param name="json">The object.</param>
    /// <param name="name">The property.</param>
    /// <returns>The ID, or null.</returns>
    private static GuildId? GuildOf(JsonElement? json, string name) => IdOf(json, name) is { } id ? new GuildId(id) : null;

    /// <summary>An ID from the address's query.</summary>
    /// <param name="query">The query, with or without its question mark.</param>
    /// <param name="name">The query field.</param>
    /// <returns>The ID, or null.</returns>
    private static ulong? QueryId(ReadOnlySpan<char> query, ReadOnlySpan<char> name)
    {
        var rest = query.TrimStart('?');
        while (!rest.IsEmpty)
        {
            var next = rest.IndexOf('&');
            var pair = next < 0 ? rest : rest[..next];
            var equals = pair.IndexOf('=');
            if (equals > 0 && pair[..equals].SequenceEqual(name) && ulong.TryParse(pair[(equals + 1)..], out var id))
            {
                return id;
            }

            rest = next < 0 ? [] : rest[(next + 1)..];
        }

        return null;
    }
}
