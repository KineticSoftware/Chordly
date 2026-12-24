using System.Globalization;

namespace Chordly.Access;

/// <summary>What a request to Discord's API acts on, as far as its method and path tell.</summary>
internal enum RouteTarget
{
    /// <summary>The path is not one the guard knows, so it cannot say where the request goes.</summary>
    Unknown,

    /// <summary>Nothing that belongs to a server or to direct messages: the bot itself, its application or a public list.</summary>
    BotWide,

    /// <summary>A server named in the path.</summary>
    Server,

    /// <summary>A channel named in the path; which server it is in has to be looked up.</summary>
    Channel,

    /// <summary>A webhook named in the path.</summary>
    Webhook,

    /// <summary>An invite code named in the path.</summary>
    Invite,

    /// <summary>One purchase of the application; which server it belongs to has to be looked up.</summary>
    Entitlement,

    /// <summary>The list of the application's purchases, filtered by the query.</summary>
    EntitlementList,

    /// <summary>A new test purchase, whose owner is in the body.</summary>
    NewEntitlement,

    /// <summary>Opening a direct message, whose user is in the body.</summary>
    NewDirectMessage,

    /// <summary>A request whose channel is only named in the body (starting a stage).</summary>
    ChannelInBody,
}

/// <summary>A request to Discord sorted by what it acts on.</summary>
/// <param name="Target">The kind of thing.</param>
/// <param name="Id">The server, channel, webhook or purchase ID.</param>
/// <param name="LookUpLength">For what has to be looked up: how much of the path is the address to read it at.</param>
/// <param name="BodyChannel">The body field that names a second channel, when there is one.</param>
internal readonly record struct DiscordRoute(RouteTarget Target, ulong Id = 0, int LookUpLength = 0, string? BodyChannel = null)
{
    private const int MaxSegments = 12;

    /// <summary>Finds the path after the API version in an address, such as <c>channels/1</c>.</summary>
    /// <param name="pathAndQuery">The address from its first slash, such as <c>/api/v10/channels/1?limit=5</c>.</param>
    /// <returns>Where the path is; empty when there is no API version.</returns>
    internal static Range PathIn(ReadOnlySpan<char> pathAndQuery)
    {
        var query = pathAndQuery.IndexOf('?');
        var end = query < 0 ? pathAndQuery.Length : query;
        var version = pathAndQuery[..end].IndexOf("/api/v", StringComparison.Ordinal);
        if (version < 0)
        {
            return end..end;
        }

        var afterVersion = version + "/api/v".Length;
        var slash = pathAndQuery[afterVersion..end].IndexOf('/');
        return slash < 0 ? end..end : (afterVersion + slash + 1)..end;
    }

    /// <summary>Sorts a request.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path after the API version, without the query, such as <c>channels/1/messages</c>.</param>
    /// <returns>What it acts on.</returns>
    public static DiscordRoute Classify(HttpMethod method, ReadOnlySpan<char> path)
    {
        Span<Range> parts = stackalloc Range[MaxSegments];
        var count = path.Split(parts, '/', StringSplitOptions.RemoveEmptyEntries);
        if (count == 0)
        {
            return default;
        }

        var get = method == HttpMethod.Get;
        var post = method == HttpMethod.Post;
        var second = count > 1 ? path[parts[1]] : default;
        var third = count > 2 ? path[parts[2]] : default;

        switch (path[parts[0]])
        {
            case "guilds" when second is "templates":
                return get ? new(RouteTarget.BotWide) : default;

            case "guilds":
                return TryId(second, out var guild) ? new(RouteTarget.Server, guild) : default;

            case "channels" when TryId(second, out var channel):
                var field = post && count == 3 && third is "followers" ? "webhook_channel_id"
                    : post && count == 3 && third is "messages" ? "message_reference"
                    : null;
                return new(RouteTarget.Channel, channel, BodyChannel: field);

            // The answer to a slash command. Its token is not a webhook that can be looked up, and /botname has checked the server.
            case "webhooks" when count == 5 && path[parts[3]] is "messages" && path[parts[4]] is "@original":
                return new(RouteTarget.BotWide);

            case "webhooks" when TryId(second, out var webhook):
                // Editing a webhook with the bot's token can move it, and the new channel is only in the body.
                var moved = method == HttpMethod.Patch && count == 2 ? "channel_id" : null;
                return new(RouteTarget.Webhook, webhook, parts[count > 2 ? 2 : 1].End.Value, moved);

            case "invites" when count > 1:
                return new(RouteTarget.Invite, LookUpLength: parts[1].End.Value);

            case "stage-instances" when count == 1:
                return post ? new(RouteTarget.ChannelInBody, BodyChannel: "channel_id") : default;

            case "stage-instances" when TryId(second, out var stage):
                return new(RouteTarget.Channel, stage);

            case "users" when second is "@me":
                return third switch
                {
                    "" => new(RouteTarget.BotWide),
                    "channels" => post ? new(RouteTarget.NewDirectMessage) : new(RouteTarget.BotWide),
                    "guilds" when count == 3 => new(RouteTarget.BotWide),
                    "guilds" => TryId(path[parts[3]], out var own) ? new(RouteTarget.Server, own) : default,
                    "connections" or "applications" => new(RouteTarget.BotWide),
                    _ => default,
                };

            case "users":
                return get && count == 2 ? new(RouteTarget.BotWide) : default;

            case "applications" when count <= 2 || second is "@me":
                return new(RouteTarget.BotWide);

            // What the application sells. It is in Discord's documentation but not in its published spec.
            case "applications" when third is "skus" && count == 3:
                return get ? new(RouteTarget.BotWide) : default;

            case "applications" when third is "guilds":
                return count > 3 && TryId(path[parts[3]], out var commands) ? new(RouteTarget.Server, commands) : default;

            case "applications" when third is "entitlements" && count == 3:
                return get ? new(RouteTarget.EntitlementList) : post ? new(RouteTarget.NewEntitlement) : default;

            case "applications" when third is "entitlements":
                return TryId(path[parts[3]], out var entitlement) ? new(RouteTarget.Entitlement, entitlement, parts[3].End.Value) : default;

            case "applications" when third is "emojis" or "commands" or "role-connections" or "activity-instances":
                return new(RouteTarget.BotWide);

            case "stickers":
                return get ? new(RouteTarget.BotWide) : default;

            case "oauth2" or "gateway" or "voice" or "sticker-packs" or "soundboard-default-sounds" or "skus" or "interactions":
                return new(RouteTarget.BotWide);

            default:
                return default;
        }
    }

    /// <summary>Reads a path segment as an ID.</summary>
    /// <param name="text">The segment.</param>
    /// <param name="id">The ID, when it is one.</param>
    /// <returns>True when the segment is an ID.</returns>
    private static bool TryId(ReadOnlySpan<char> text, out ulong id) => ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id != 0;
}
