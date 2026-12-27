using System.Net;
using NetCord;
using NetCord.Rest;
using NetCord.Rest.RateLimits;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// Stands for Discord and the network: it reads the request as sending would and answers from <see cref="Fixtures"/>. It costs as
/// little as it can, so what is measured is NetCord and Chordly. Real HTTP, TLS and rate-limit headers are not part of it.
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
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Answer(request)) });
    }

    public void AddDefaultHeader(string name, IEnumerable<string> values)
    {
    }

    public void Dispose()
    {
    }

    private static byte[] Answer(HttpRequestMessage request)
    {
        var uri = request.RequestUri!;
        var path = uri.AbsolutePath;
        if (path.EndsWith("/messages/search", StringComparison.Ordinal))
        {
            return Fixtures.SearchPage;
        }

        if (path.EndsWith("/messages", StringComparison.Ordinal))
        {
            return request.Method != HttpMethod.Get ? Fixtures.OneMessage
                : uri.Query.EndsWith("limit=10", StringComparison.Ordinal) ? Fixtures.SmallMessagePage
                : Fixtures.MessagePage;
        }

        if (path.EndsWith("/channels", StringComparison.Ordinal))
        {
            return Fixtures.ChannelList;
        }

        if (path.EndsWith("/roles", StringComparison.Ordinal))
        {
            return Fixtures.RoleList;
        }

        if (path.EndsWith("/members", StringComparison.Ordinal))
        {
            return Fixtures.MemberPage;
        }

        if (path.EndsWith("/applications/@me", StringComparison.Ordinal))
        {
            return Fixtures.Application;
        }

        if (path.Contains("/messages/", StringComparison.Ordinal))
        {
            // Adding a reaction has no body in its answer; editing a message gives the message back.
            return path.Contains("/reactions/", StringComparison.Ordinal) ? [] : Fixtures.OneMessage;
        }

        if (path.EndsWith("/guilds/444444444444444444", StringComparison.Ordinal))
        {
            return Fixtures.Guild;
        }

        if (path.EndsWith("/users/222222222222222222", StringComparison.Ordinal))
        {
            return Fixtures.User;
        }

        return path.EndsWith("/channels/333333333333333333", StringComparison.Ordinal)
            ? Fixtures.OneChannel
            : throw new InvalidOperationException($"No canned answer for {request.Method} {path}.");
    }
}
