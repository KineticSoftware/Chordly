using System.Globalization;
using System.Net;
using NetCord;
using NetCord.Rest;
using NetCord.Rest.RateLimits;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// Stands for Discord and the network: it reads the request as sending would and answers for the server described at
/// <see cref="Fixtures"/>, page by page where Discord does. An answer is the same array every time, and reading the request makes no
/// strings, so what is measured is NetCord and Chordly. Real HTTP, TLS and rate-limit headers are not part of it.
/// </summary>
internal sealed class CannedDiscord : IRestRequestHandler
{
    public static RestClient CreateClient() => new(new BotToken(Fixtures.Token), new RestClientConfiguration
    {
        RequestHandler = new CannedDiscord(),

        // NetCord holds a client to 50 requests a second. Its limiter stays, since it is part of the cost; only the ceiling goes.
        RateLimitManager = new RateLimitManager(new RateLimitManagerConfiguration { GlobalRateLimit = int.MaxValue }),
    });

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        // Reading the body is what makes NetCord serialize it, as sending would.
        request.Content?.CopyToAsync(Stream.Null, cancellationToken).GetAwaiter().GetResult();
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Answer(request.Method == HttpMethod.Get, request.RequestUri!.OriginalString)) });
    }

    public void AddDefaultHeader(string name, IEnumerable<string> values)
    {
    }

    public void Dispose()
    {
    }

    /// <summary>What Discord would answer.</summary>
    /// <param name="get">True for a GET.</param>
    /// <param name="address">The address as NetCord wrote it. The parts Uri would give are new strings, and would be counted as the server's.</param>
    /// <returns>The body, the same array every time.</returns>
    internal static byte[] Answer(bool get, ReadOnlySpan<char> address)
    {
        var question = address.IndexOf('?');
        var path = question < 0 ? address : address[..question];
        var query = question < 0 ? default : address[(question + 1)..];
        if (path.EndsWith("/messages/search", StringComparison.Ordinal))
        {
            return MessageFixtures.SearchPage((int)Number(query, "offset", 0), Limit(query, otherwise: 25, most: 25));
        }

        if (path.EndsWith("/channels/333333333333333333/messages", StringComparison.Ordinal))
        {
            return get
                ? MessageFixtures.Page(Number(Only(query, "before"), "before", 0), Limit(query, otherwise: 50, most: 100))
                : MessageFixtures.One;
        }

        if (path.EndsWith("/channels", StringComparison.Ordinal))
        {
            return ChannelFixtures.All;
        }

        if (path.EndsWith("/roles", StringComparison.Ordinal))
        {
            return RoleFixtures.All;
        }

        if (path.EndsWith("/roles/member-counts", StringComparison.Ordinal))
        {
            return RoleFixtures.MemberCounts;
        }

        if (path.EndsWith("/members", StringComparison.Ordinal))
        {
            return MemberFixtures.Page(Number(Only(query, "after"), "after", 0), Limit(query, otherwise: 1, most: 1000));
        }

        if (path.EndsWith("/applications/@me", StringComparison.Ordinal))
        {
            return Fixtures.Application;
        }

        if (path.Contains("/messages/", StringComparison.Ordinal))
        {
            // Adding a reaction has no body in its answer; editing a message gives the message back.
            return path.Contains("/reactions/", StringComparison.Ordinal) ? [] : MessageFixtures.One;
        }

        if (path.EndsWith("/guilds/444444444444444444", StringComparison.Ordinal))
        {
            return Fixtures.Guild;
        }

        if (path.EndsWith("/users/222222222222222222", StringComparison.Ordinal))
        {
            return Fixtures.Owner;
        }

        return path.EndsWith("/channels/333333333333333333", StringComparison.Ordinal)
            ? ChannelFixtures.One
            : throw new InvalidOperationException($"No canned answer for {(get ? "GET" : "changing")} {address}.");
    }

    /// <summary>The query, once it is sure that it pages the one way there are canned pages for.</summary>
    /// <param name="query">The query, without its question mark.</param>
    /// <param name="direction">The paging parameter that is answered: <c>before</c> or <c>after</c>.</param>
    /// <returns>The same query.</returns>
    private static ReadOnlySpan<char> Only(ReadOnlySpan<char> query, string direction)
    {
        foreach (var part in query.Split('&'))
        {
            var name = query[part];
            name = name[..Math.Max(name.IndexOf('='), 0)];
            if (name is "before" or "after" or "around" && !name.SequenceEqual(direction))
            {
                throw new InvalidOperationException($"No canned pages for {query}.");
            }
        }

        return query;
    }

    /// <summary>How many items a query asks for, which has to be a number Discord takes.</summary>
    /// <param name="query">The query, without its question mark.</param>
    /// <param name="otherwise">Discord's default.</param>
    /// <param name="most">The most Discord gives.</param>
    /// <returns>The number of items.</returns>
    private static int Limit(ReadOnlySpan<char> query, int otherwise, int most)
        => Number(query, "limit", (ulong)otherwise) is var limit && limit >= 1 && limit <= (ulong)most
            ? (int)limit
            : throw new InvalidOperationException($"Discord takes a limit of 1 to {most} here: {query}.");

    /// <summary>The number a query gives for a name.</summary>
    /// <param name="query">The query, without its question mark.</param>
    /// <param name="name">The name.</param>
    /// <param name="otherwise">The number when the query does not have the name: Discord's default.</param>
    /// <returns>The number.</returns>
    private static ulong Number(ReadOnlySpan<char> query, string name, ulong otherwise)
    {
        foreach (var part in query.Split('&'))
        {
            var pair = query[part];
            if (pair.StartsWith(name, StringComparison.Ordinal) && pair.Length > name.Length && pair[name.Length] == '=')
            {
                return ulong.Parse(pair[(name.Length + 1)..], CultureInfo.InvariantCulture);
            }
        }

        return otherwise;
    }
}
