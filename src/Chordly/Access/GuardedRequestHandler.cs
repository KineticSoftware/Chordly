using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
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

    /// <summary>How many look-ups are remembered before the memory is cleared.</summary>
    private const int MaxRemembered = 10_000;

    // A channel, webhook or invite never moves to another server, so what was looked up stays true.
    private readonly ConcurrentDictionary<string, Owner> _owners = new(StringComparer.Ordinal);

    /// <summary>Where a looked-up thing lives: a server, or a direct message with a user.</summary>
    /// <param name="Guild">The server, or null.</param>
    /// <param name="Direct">True for a direct message or group.</param>
    /// <param name="User">The other user of a direct message.</param>
    private sealed record Owner(ulong? Guild, bool Direct = false, ulong? User = null);

    /// <summary>Puts the guard in front of a handler, unless nothing is limited.</summary>
    /// <param name="inner">Sends the requests.</param>
    /// <param name="policy">The limits.</param>
    /// <returns>The handler to use.</returns>
    public static IRestRequestHandler Wrap(IRestRequestHandler inner, AccessPolicy policy)
        => policy.Restricts ? new GuardedRequestHandler(inner, policy) : inner;

    /// <inheritdoc />
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        var (root, path) = SplitPath(request.RequestUri!);
        var route = DiscordRoute.Classify(request.Method, path);

        if (await CheckAsync(request, route, root, cancellationToken) is { } failedLookup)
        {
            return failedLookup;
        }

        return await inner.SendAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public void AddDefaultHeader(string name, IEnumerable<string> values) => inner.AddDefaultHeader(name, values);

    /// <inheritdoc />
    public void Dispose() => inner.Dispose();

    /// <summary>Splits an address into the API root and the path after it.</summary>
    /// <param name="address">The request's address.</param>
    /// <returns>The root, such as <c>https://discord.com/api/v10/</c>, and the path, such as <c>channels/1</c>.</returns>
    private static (string Root, string Path) SplitPath(Uri address)
    {
        var whole = address.GetLeftPart(UriPartial.Path);
        var version = whole.IndexOf("/api/v", StringComparison.Ordinal);
        var end = version < 0 ? -1 : whole.IndexOf('/', version + "/api/v".Length);
        return end < 0 ? (whole, string.Empty) : (whole[..(end + 1)], whole[(end + 1)..]);
    }

    /// <summary>Checks one request.</summary>
    /// <param name="request">The request.</param>
    /// <param name="route">What it acts on.</param>
    /// <param name="root">The API root, for look-ups.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null to send the request, or Discord's answer to a look-up that failed, so the caller sees why.</returns>
    /// <exception cref="McpException">The request is outside the limits.</exception>
    private async Task<HttpResponseMessage?> CheckAsync(HttpRequestMessage request, DiscordRoute route, string root, CancellationToken cancellationToken)
    {
        switch (route.Target)
        {
            case RouteTarget.BotWide:
                return null;

            case RouteTarget.Server:
                RequireServer(route.Id);
                return null;

            case RouteTarget.Channel:
                if (await CheckChannelAsync(route.Id, root, cancellationToken) is { } failed)
                {
                    return failed;
                }

                return route.BodyChannel is null ? null : await CheckBodyChannelAsync(request, route.BodyChannel, root, cancellationToken);

            case RouteTarget.ChannelInBody:
                return await CheckBodyChannelAsync(request, route.BodyChannel!, root, cancellationToken);

            case RouteTarget.NewDirectMessage:
                using (var body = await ReadBodyAsync(request, cancellationToken))
                {
                    if (!policy.AllowsDirectMessage(IdOf(body?.RootElement, "recipient_id")))
                    {
                        throw new McpException(DirectRefused);
                    }
                }

                return null;

            // The rest only matter when servers are limited.
            case RouteTarget.Webhook when policy.LimitsServers:
                var webhook = route.Extra is null ? $"webhooks/{route.Id}" : $"webhooks/{route.Id}/{route.Extra}";
                if (await CheckOwnerAsync(root, webhook, static json => new Owner(IdOf(json, "guild_id")), cancellationToken) is { } unknownWebhook)
                {
                    return unknownWebhook;
                }

                return route.BodyChannel is null ? null : await CheckBodyChannelAsync(request, route.BodyChannel, root, cancellationToken);

            case RouteTarget.Invite when policy.LimitsServers:
                return await CheckOwnerAsync(root, $"invites/{route.Extra}", static json => new Owner(IdOf(json, "guild_id") ?? IdOf(Child(json, "guild"), "id")), cancellationToken);

            case RouteTarget.Entitlement when policy.LimitsServers:
                return await CheckOwnerAsync(
                    root,
                    $"applications/{route.Extra}/entitlements/{route.Id}",
                    static json => new Owner(IdOf(json, "guild_id"), Direct: IdOf(json, "guild_id") is null),
                    cancellationToken,
                    userOwnedIsFine: true);

            case RouteTarget.EntitlementList when policy.LimitsServers:
                RequireServer(QueryId(request.RequestUri!, "guild_id")
                    ?? throw new McpException("With CHORDLY_ALLOWED_GUILD_IDS set, entitlements can only be listed for one server: give its guildId."));
                return null;

            case RouteTarget.NewEntitlement when policy.LimitsServers:
                using (var body = await ReadBodyAsync(request, cancellationToken))
                {
                    // owner_type 1 is a server, 2 a user.
                    if (body?.RootElement is { } owner && owner.TryGetProperty("owner_type", out var type) && type.ValueKind == JsonValueKind.Number && type.GetInt32() == 1)
                    {
                        RequireServer(IdOf(owner, "owner_id") ?? throw new McpException(Unplaced));
                    }
                }

                return null;

            case RouteTarget.Unknown when policy.LimitsServers:
                throw new McpException(Unplaced);

            default:
                return null;
        }
    }

    /// <summary>Refuses a server that is not on the list.</summary>
    /// <param name="guildId">The server.</param>
    /// <exception cref="McpException">The server is not allowed.</exception>
    private void RequireServer(ulong guildId)
    {
        if (!policy.AllowsServer(guildId))
        {
            throw new McpException(ServerRefused);
        }
    }

    /// <summary>Checks a channel, which may be a direct message.</summary>
    /// <param name="channelId">The channel.</param>
    /// <param name="root">The API root.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed, or Discord's answer when the look-up failed.</returns>
    private Task<HttpResponseMessage?> CheckChannelAsync(ulong channelId, string root, CancellationToken cancellationToken)
        => CheckOwnerAsync(
            root,
            $"channels/{channelId}",
            static json =>
            {
                // Type 1 is a direct message, type 3 a group.
                var type = json.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : -1;
                if (type is not (1 or 3))
                {
                    return new Owner(IdOf(json, "guild_id"));
                }

                ulong? user = type == 1 && json.TryGetProperty("recipients", out var people) && people.ValueKind == JsonValueKind.Array && people.GetArrayLength() == 1
                    ? IdOf(people[0], "id")
                    : null;
                return new Owner(null, Direct: true, user);
            },
            cancellationToken);

    /// <summary>Checks the channel a request names in its body, if it names one.</summary>
    /// <param name="request">The request.</param>
    /// <param name="field">The body field.</param>
    /// <param name="root">The API root.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Null when allowed, or Discord's answer when the look-up failed.</returns>
    /// <exception cref="McpException">The body cannot be read.</exception>
    private async Task<HttpResponseMessage?> CheckBodyChannelAsync(HttpRequestMessage request, string field, string root, CancellationToken cancellationToken)
    {
        ulong? channel;
        using (var body = await ReadBodyAsync(request, cancellationToken))
        {
            var json = body?.RootElement ?? throw new McpException(Unplaced);
            channel = field == "message_reference" ? IdOf(Child(json, field), "channel_id") : IdOf(json, field);
        }

        return channel is { } id ? await CheckChannelAsync(id, root, cancellationToken) : null;
    }

    /// <summary>Looks up where something lives, unless it is remembered, and refuses it when that is not allowed.</summary>
    /// <param name="root">The API root.</param>
    /// <param name="path">What to read.</param>
    /// <param name="read">Takes the owner from Discord's answer.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="userOwnedIsFine">True when something that belongs to a user rather than a server is allowed.</param>
    /// <returns>Null when allowed, or Discord's answer when the look-up failed.</returns>
    private async Task<HttpResponseMessage?> CheckOwnerAsync(string root, string path, Func<JsonElement, Owner> read, CancellationToken cancellationToken, bool userOwnedIsFine = false)
    {
        if (!_owners.TryGetValue(path, out var owner))
        {
            using var lookup = new HttpRequestMessage(HttpMethod.Get, root + path);
            var response = await inner.SendAsync(lookup, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return await RelayAsync(response, cancellationToken);
            }

            using (response)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                owner = read(json.RootElement);
            }

            if (_owners.Count >= MaxRemembered)
            {
                _owners.Clear();
            }

            _owners[path] = owner;
        }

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

        return null;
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

    /// <summary>Reads a request's JSON body and leaves it able to be sent.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The body, or null when there is none or it is not JSON.</returns>
    private static async Task<JsonDocument?> ReadBodyAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Content is not { } content)
        {
            return null;
        }

        // Buffered so that the request can still be sent after it has been read.
        await content.LoadIntoBufferAsync(cancellationToken);
        var bytes = await content.ReadAsByteArrayAsync(cancellationToken);
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            return null;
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

    /// <summary>An ID from the address's query.</summary>
    /// <param name="address">The request's address.</param>
    /// <param name="name">The query field.</param>
    /// <returns>The ID, or null.</returns>
    private static ulong? QueryId(Uri address, string name)
    {
        foreach (var pair in address.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0 && pair.AsSpan(0, equals).SequenceEqual(name) && ulong.TryParse(pair.AsSpan(equals + 1), out var id))
            {
                return id;
            }
        }

        return null;
    }
}
