using System.Text.RegularExpressions;
using Chordly.Tests.Support;

[assembly: AssemblyFixture(typeof(Chordly.Tests.Repository.ApiRouteAudit))]

namespace Chordly.Tests.Repository;

/// <summary>
/// When the whole suite has run, checks that every operation docs/API-COVERAGE.md claims a tool covers was actually requested by
/// some test (R-095), so a row that is simply wrong cannot stay. The check needs every test to have run, so it only runs when the
/// environment variable <c>API_ROUTE_CHECK</c> is set (the Test workflow sets it); a filtered run would report false gaps.
/// </summary>
public sealed partial class ApiRouteAudit : IDisposable
{
    /// <summary>Runs the check after the last test, when it was asked for.</summary>
    public void Dispose()
    {
        if (Environment.GetEnvironmentVariable("API_ROUTE_CHECK") is not ("1" or "true"))
        {
            return;
        }

        var claimed = ClaimedOperations();
        var called = ApiRoutes.Called(ApiRoutes.Seen(), ApiRoutes.Operations());
        var untested = claimed.Where(id => !called.Contains(id)).Order(StringComparer.Ordinal).ToArray();
        if (untested.Length > 0)
        {
            throw new InvalidOperationException(
                "docs/API-COVERAGE.md says a tool covers these operations, but no test sends their method and path (fix the row, or add a test that calls the tool): "
                + string.Join(", ", untested));
        }
    }

    /// <summary>The operations whose row names a tool.</summary>
    /// <returns>The operation IDs.</returns>
    internal static HashSet<string> ClaimedOperations()
    {
        var lines = File.ReadAllLines(RepoRoot.File("docs", "API-COVERAGE.md"));
        var start = Array.FindIndex(lines, l => l.StartsWith("## Every operation", StringComparison.Ordinal));
        return [.. lines[(start + 1)..]
            .Where(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains(" `/", StringComparison.Ordinal))
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .Where(cells => ToolName().IsMatch(cells[3]))
            .Select(cells => cells[2].Trim('`'))];
    }

    [GeneratedRegex("`([a-z]+(?:_[a-z]+)+)`", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ToolName();
}
