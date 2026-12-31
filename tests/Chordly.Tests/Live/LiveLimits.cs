using System.Collections.Concurrent;
using System.Globalization;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// Remembers how many more requests of a kind Discord said it will take, which the client library does not tell. Some limits last an
/// hour, and a step that cannot be finished within one is better left out than waited for.
/// </summary>
/// <param name="inner">Sends the requests.</param>
internal sealed class LiveLimits(IRestRequestHandler inner) : IRestRequestHandler
{
    private readonly ConcurrentDictionary<(HttpMethod Method, string Route), int> _left = new();

    /// <summary>How many more requests Discord takes for now.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="route">The end of the route, such as "/widget".</param>
    /// <returns>The number after the last such request, or null when there was none or Discord named no limit.</returns>
    public int? Left(HttpMethod method, string route)
        => _left.TryGetValue((method, route[(route.LastIndexOf('/') + 1)..]), out var left) ? left : null;

    /// <inheritdoc />
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        var (method, path) = (request.Method, request.RequestUri!.AbsolutePath);
        var response = await inner.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var values)
            && int.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var left))
        {
            _left[(method, path[(path.LastIndexOf('/') + 1)..])] = left;
        }

        return response;
    }

    /// <inheritdoc />
    public void AddDefaultHeader(string name, IEnumerable<string> values) => inner.AddDefaultHeader(name, values);

    public void Dispose() => inner.Dispose();
}
