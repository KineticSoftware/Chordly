using System.Text.RegularExpressions;
using Chordly.Tests.Support;

namespace Chordly.Tests.Repository;

/// <summary>
/// docs/API-COVERAGE.md maps every operation in Discord's published API spec to the tool that covers it or to a reason it is left
/// out (R-092). These tests read only the pinned list docs/api-operations.tsv, never the live spec, so they work offline and a new
/// Discord release cannot fail a build (R-094).
/// </summary>
public partial class ApiCoverageTests
{
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE"];
    private static readonly string[] Reasons = ["no-bot", "interaction", "portal", "no-value"];
    private static readonly string[] Schemes = ["BotToken", "OAuth2", "BotToken|OAuth2"];

    [Fact]
    public void The_pinned_operation_list_is_well_formed()
    {
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(ListPath()))
        {
            var cells = line.Split('\t');
            if (cells.Length != 4)
            {
                problems.Add($"not four tab-separated columns: {line}");
                continue;
            }

            var (method, path, id, scheme) = (cells[0], cells[1], cells[2], cells[3]);
            if (!Methods.Contains(method))
            {
                problems.Add($"{id}: unknown method {method}");
            }

            if (!path.StartsWith('/'))
            {
                problems.Add($"{id}: path {path} does not start with /");
            }

            if (!Schemes.Contains(scheme))
            {
                problems.Add($"{id}: unknown security {scheme}");
            }

            if (!seen.Add(id))
            {
                problems.Add($"{id}: listed twice");
            }
        }

        Assert.NotEmpty(seen);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void Every_operation_in_the_pinned_list_has_one_row_in_the_coverage_doc_and_the_reverse()
    {
        var listed = Operations().ToDictionary(o => o.Id, StringComparer.Ordinal);
        var rows = Rows();

        var duplicated = rows.GroupBy(r => r.Id, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        var missing = listed.Keys.Where(id => rows.All(r => r.Id != id)).ToArray();
        var invented = rows.Where(r => !listed.ContainsKey(r.Id)).Select(r => r.Id).ToArray();
        var moved = rows.Where(r => listed.TryGetValue(r.Id, out var op) && $"{op.Method} {op.Path}" != r.Route).Select(r => r.Id).ToArray();

        Assert.True(duplicated.Length == 0, $"docs/API-COVERAGE.md has more than one row for: {string.Join(", ", duplicated)}");
        Assert.True(missing.Length == 0, $"docs/API-COVERAGE.md has no row for these spec operations (add one, as covered, left out or a gap): {string.Join(", ", missing)}");
        Assert.True(invented.Length == 0, $"docs/API-COVERAGE.md has rows for operations that are not in docs/api-operations.tsv: {string.Join(", ", invented)}");
        Assert.True(moved.Length == 0, $"The method and path in these rows differ from docs/api-operations.tsv: {string.Join(", ", moved)}");
    }

    [Fact]
    public void Every_row_is_covered_by_a_real_tool_or_left_out_with_a_reason_or_a_gap()
    {
        var tools = ExpectedTools.Names.ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var row in Rows())
        {
            var named = ToolName().Matches(row.Status).Select(m => m.Groups[1].Value).ToArray();
            if (named.Length > 0)
            {
                problems.AddRange(named.Where(name => !tools.Contains(name)).Select(name => $"{row.Id}: there is no tool {name}"));
            }
            else if (row.Status != "gap" && !Reasons.Contains(row.Status))
            {
                problems.Add($"{row.Id}: status '{row.Status}' is neither a tool, gap, nor one of {string.Join(", ", Reasons)}");
            }
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void Every_tool_covers_at_least_one_operation()
    {
        var used = Rows().SelectMany(r => ToolName().Matches(r.Status).Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        var unused = ExpectedTools.Names.Where(name => !used.Contains(name)).ToArray();

        Assert.True(unused.Length == 0, $"No row of docs/API-COVERAGE.md names these tools (list the operations they cover): {string.Join(", ", unused)}");
    }

    [Fact]
    public void The_gap_list_matches_the_rows_marked_gap()
    {
        var lines = File.ReadAllLines(DocPath());
        var start = Array.FindIndex(lines, l => l.StartsWith("## Gaps", StringComparison.Ordinal));
        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        var listed = lines[(start + 1)..end]
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => OperationId().Match(l.Split('|')[1]).Groups[1].Value)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var marked = Rows().Where(r => r.Status == "gap").Select(r => r.Id).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(marked, listed);
    }

    private static List<(string Method, string Path, string Id)> Operations()
        => [.. File.ReadAllLines(ListPath()).Select(l => l.Split('\t')).Select(c => (c[0], c[1], c[2]))];

    // The rows of the "Every operation" table: | METHOD `path` | `operationId` | status | note |
    internal static List<(string Route, string Id, string Status)> Rows()
    {
        var lines = File.ReadAllLines(DocPath());
        var start = Array.FindIndex(lines, l => l.StartsWith("## Every operation", StringComparison.Ordinal));
        return [.. lines[(start + 1)..]
            .Where(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains(" `/", StringComparison.Ordinal))
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .Select(cells => (cells[1].Replace("`", string.Empty, StringComparison.Ordinal), OperationId().Match(cells[2]).Groups[1].Value, cells[3]))];
    }

    private static string ListPath() => RepoRoot.File("docs", "api-operations.tsv");

    private static string DocPath() => RepoRoot.File("docs", "API-COVERAGE.md");

    [GeneratedRegex("`([a-z]+(?:_[a-z]+)+)`", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ToolName();

    [GeneratedRegex("`([a-z0-9_]+)`", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OperationId();
}
