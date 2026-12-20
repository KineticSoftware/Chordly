using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Chordly.Tests.Support;

/// <summary>
/// The method and path of every request the tests send to the fake Discord, matched against the operations of Discord's API spec
/// (docs/api-operations.tsv) so a row of docs/API-COVERAGE.md that claims coverage can be checked against a real request (R-095).
/// </summary>
internal static partial class ApiRoutes
{
    /// <summary>One operation of the pinned spec list.</summary>
    /// <param name="Method">The HTTP method, upper case.</param>
    /// <param name="Path">The path template, such as <c>/guilds/{guild_id}/members</c>.</param>
    /// <param name="Id">The operation ID.</param>
    internal sealed record Operation(string Method, string Path, string Id)
    {
        /// <summary>The path template as a pattern: each <c>{name}</c> matches one segment.</summary>
        public Regex Pattern { get; } = new("^" + PlaceHolder().Replace(Regex.Escape(Path), "[^/]+") + "$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        /// <summary>How many segments are fixed text; the operation with more of them is the closer match.</summary>
        public int Literals { get; } = Path.Split('/').Count(s => s.Length > 0 && !s.StartsWith('{'));
    }

    private static readonly ConcurrentDictionary<string, byte> s_seen = new(StringComparer.Ordinal);

    /// <summary>Notes a request the fake Discord received.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path without the API version or the query.</param>
    public static void Record(string method, string path) => s_seen[method + " " + path] = 0;

    /// <summary>The requests seen so far, as "METHOD /path".</summary>
    /// <returns>The requests.</returns>
    public static IReadOnlyCollection<string> Seen() => [.. s_seen.Keys];

    /// <summary>Reads the pinned list of spec operations.</summary>
    /// <returns>The operations.</returns>
    public static List<Operation> Operations()
        => [.. File.ReadAllLines(RepoRoot.File("docs", "api-operations.tsv")).Where(l => l.Length > 0).Select(l => l.Split('\t')).Select(c => new Operation(c[0], c[1], c[2]))];

    /// <summary>Finds the operations the requests called. A request counts for the closest operation only, so a call to <c>/channels/1/messages/pins</c> is not also a call to <c>/channels/{channel_id}/messages/{message_id}</c>.</summary>
    /// <param name="requests">The requests, as "METHOD /path".</param>
    /// <param name="operations">The operations of the spec.</param>
    /// <returns>The IDs of the operations that were called.</returns>
    public static HashSet<string> Called(IEnumerable<string> requests, IReadOnlyList<Operation> operations)
    {
        var called = new HashSet<string>(StringComparer.Ordinal);
        foreach (var request in requests)
        {
            var space = request.IndexOf(' ', StringComparison.Ordinal);
            var (method, path) = (request[..space], request[(space + 1)..]);
            var best = operations
                .Where(o => o.Method == method && o.Pattern.IsMatch(path))
                .OrderByDescending(o => o.Literals)
                .FirstOrDefault();
            if (best is not null)
            {
                called.Add(best.Id);
            }
        }

        return called;
    }

    [GeneratedRegex(@"\\\{[a-z0-9_]+\}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PlaceHolder();
}
