using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using NetCord.Rest;
using NetCord.Rest.RateLimits;

namespace Chordly.Tests.Live;

/// <summary>
/// Remembers how many more requests of a kind Discord said it will take, which the client library does not tell, and keeps the
/// library from waiting for a limit that lasts long. Of some limits Discord gives one request back every minute or so and names the
/// time until all of them are back, which can be a day; the library waits for that once none is left.
/// </summary>
/// <param name="inner">Sends the requests.</param>
internal sealed class LiveLimits(IRestRequestHandler inner) : IRestRequestHandler
{
    /// <summary>The longest limit that a request waits for. The limits that every run meets last a minute or less.</summary>
    internal static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<(HttpMethod Method, string Route), int> _left = new();

    /// <summary>How many more requests Discord takes for now.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="route">The end of the route, such as "/widget".</param>
    /// <returns>The number after the last such request, or null when there was none or Discord named no limit.</returns>
    public int? Left(HttpMethod method, string route)
        => _left.TryGetValue((method, route[(route.LastIndexOf('/') + 1)..]), out var left) ? left : null;

    /// <inheritdoc />
    /// <exception cref="RestRateLimitedException">Discord refused the request because of a limit that lasts longer than <see cref="LongestWait"/>.</exception>
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        var (method, path) = (request.Method, request.RequestUri!.AbsolutePath);
        var response = await inner.SendAsync(request, cancellationToken);
        if (Number(response, "X-RateLimit-Remaining") is { } left)
        {
            _left[(method, path[(path.LastIndexOf('/') + 1)..])] = (int)left;
        }

        var reset = TimeSpan.FromSeconds(Number(response, "X-RateLimit-Reset-After") ?? 0);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            await RefusedAsync(response, reset, method, path, cancellationToken);
        }

        if (reset > LongestWait)
        {
            // The library does not learn of this limit, so it never waits for it. Once it is used up Discord refuses.
            foreach (var name in (string[])["X-RateLimit-Bucket", "X-RateLimit-Limit", "X-RateLimit-Remaining", "X-RateLimit-Reset", "X-RateLimit-Reset-After"])
            {
                response.Headers.Remove(name);
            }
        }

        return response;
    }

    /// <summary>
    /// Ends a request that a long limit refused. For a short one it waits as long as Discord asks where the library would not: of the
    /// bot's own limits the library goes by the reset alone, and would ask again at once when that is over sooner.
    /// </summary>
    private static async Task RefusedAsync(HttpResponseMessage response, TimeSpan reset, HttpMethod method, string path, CancellationToken cancellationToken)
    {
        var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.Zero;
        var own = response.Headers.TryGetValues("X-RateLimit-Scope", out var scope) && scope.FirstOrDefault() == "user";

        // The reset is about the bot's own limit on the route, so it only counts when that is what refused the request.
        var usedUp = own && Number(response, "X-RateLimit-Remaining") is 0 ? reset : TimeSpan.Zero;
        var wait = retry > usedUp ? retry : usedUp;
        if (wait > LongestWait)
        {
            response.Dispose();
            throw new RestRateLimitedException(new Route(method, Named(path)), (int)Math.Min(wait.TotalMilliseconds, int.MaxValue), RateLimitScope.User);
        }

        if (own && retry > usedUp)
        {
            // All of it, not what the library would leave: it counts the reset from before the request, so the two waits overlap.
            await Task.Delay(retry, cancellationToken);
        }
    }


    /// <inheritdoc />
    public void AddDefaultHeader(string name, IEnumerable<string> values) => inner.AddDefaultHeader(name, values);

    public void Dispose() => inner.Dispose();

    /// <summary>What a request was about, fit for a public report: no ID, and no token of a webhook or code of an invite.</summary>
    /// <param name="path">The path, such as "/api/v10/guilds/1/roles/2".</param>
    /// <returns>The kinds in it, such as "guilds, roles".</returns>
    internal static string Named(string path)
    {
        var parts = path.Split('/');
        var kind = parts.Length > 3 ? parts[3] : "?";
        return kind is "guilds" or "channels" && parts.Length > 5 ? $"{kind}, {parts[5]}" : kind;
    }

    private static double? Number(HttpResponseMessage response, string header)
        => response.Headers.TryGetValues(header, out var values) && double.TryParse(values.FirstOrDefault(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
}
