using System.Text.Json;
using System.Text.RegularExpressions;
using Chordly.Tests.Support;

namespace Chordly.Tests.Repository;

/// <summary>
/// docs/API-DEPTH.md compares the query parameters and request body fields Discord offers for each covered operation with the
/// parameters of the tool that covers it (R-099). These tests read the pinned field list docs/api-fields.tsv, never the live spec,
/// so they work offline, and compare it with the real tool schemas: a field a tool does not match by name needs a decision.
/// </summary>
public partial class ApiDepthTests
{
    private static readonly string[] Decisions = ["param", "derived", "left out", "gap"];

    private sealed record Field(string Operation, string Where, string Name, bool Required);

    private sealed record Row(string Tool, string Field, string Decision, string Note);

    private sealed record Snapshot(
        Dictionary<string, HashSet<string>> ToolParameters,
        List<(string Tool, string Field)> Compared,
        List<(string Tool, string Field)> Unmatched);

    [Fact]
    public void The_pinned_field_list_is_well_formed_and_only_names_listed_operations()
    {
        var operations = File.ReadAllLines(RepoRoot.File("docs", "api-operations.tsv")).Select(l => l.Split('\t')[2]).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(RepoRoot.File("docs", "api-fields.tsv")))
        {
            var cells = line.Split('\t');
            if (cells.Length != 4 || cells[1] is not ("query" or "body") || cells[3] is not ("0" or "1") || cells[2].Length == 0)
            {
                problems.Add($"malformed: {line}");
                continue;
            }

            if (!operations.Contains(cells[0]))
            {
                problems.Add($"{cells[0]} is not in docs/api-operations.tsv");
            }

            if (!seen.Add($"{cells[0]} {cells[1]} {cells[2]}"))
            {
                problems.Add($"listed twice: {cells[0]} {cells[1]} {cells[2]}");
            }
        }

        Assert.NotEmpty(seen);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public async Task Every_field_that_is_not_matched_by_name_has_one_decision_and_no_decision_is_stale()
    {
        var snapshot = await LoadAsync();
        var rows = DecisionRows();

        var duplicated = rows.GroupBy(r => (r.Tool, r.Field)).Where(g => g.Count() > 1).Select(g => $"{g.Key.Tool} {g.Key.Field}").ToArray();
        var missing = snapshot.Unmatched.Where(u => !rows.Any(r => r.Tool == u.Tool && r.Field == u.Field)).Select(u => $"{u.Tool} {u.Field}").ToArray();
        var stale = rows.Where(r => !snapshot.Unmatched.Contains((r.Tool, r.Field))).Select(r => $"{r.Tool} {r.Field}").ToArray();

        Assert.True(duplicated.Length == 0, $"docs/API-DEPTH.md has more than one row for: {string.Join(", ", duplicated)}");
        Assert.True(missing.Length == 0, $"These fields are not matched by a tool parameter of the same name and have no row in docs/API-DEPTH.md (add one as param, derived, left out or gap): {string.Join(", ", missing)}");
        Assert.True(stale.Length == 0, $"These rows of docs/API-DEPTH.md are no longer needed (the field is matched now, or the tool or field is gone): {string.Join(", ", stale)}");
    }

    [Fact]
    public async Task Every_row_has_a_known_decision_and_a_note_and_a_param_row_names_parameters_the_tool_has()
    {
        var snapshot = await LoadAsync();
        var problems = new List<string>();
        foreach (var row in DecisionRows())
        {
            if (!Decisions.Contains(row.Decision))
            {
                problems.Add($"{row.Tool} {row.Field}: decision '{row.Decision}' is not one of {string.Join(", ", Decisions)}");
            }

            if (string.IsNullOrWhiteSpace(row.Note))
            {
                problems.Add($"{row.Tool} {row.Field}: no note");
            }

            if (row.Decision != "param")
            {
                continue;
            }

            var named = Backticked().Matches(row.Note).Select(m => m.Groups[1].Value).ToArray();
            if (named.Length == 0)
            {
                problems.Add($"{row.Tool} {row.Field}: a param row names the parameter in backticks");
            }

            if (snapshot.ToolParameters.TryGetValue(row.Tool, out var parameters))
            {
                problems.AddRange(named.Where(n => !parameters.Contains(n)).Select(n => $"{row.Tool} {row.Field}: the tool has no parameter {n}"));
            }
            else
            {
                problems.Add($"{row.Tool} {row.Field}: there is no tool {row.Tool}");
            }
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public async Task The_summary_and_the_gap_list_match_the_rows()
    {
        var snapshot = await LoadAsync();
        var rows = DecisionRows();
        var lines = File.ReadAllLines(DocPath());

        int Cell(string label)
        {
            var line = lines.Single(l => l.StartsWith("| " + label, StringComparison.Ordinal));
            return int.Parse(line.Split('|', StringSplitOptions.TrimEntries)[2].Replace("*", string.Empty, StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture);
        }

        Assert.Equal(snapshot.Compared.Count, Cell("Compared"));
        Assert.Equal(snapshot.Compared.Count - snapshot.Unmatched.Count, Cell("Matched by name"));
        foreach (var decision in Decisions)
        {
            var label = decision == "gap" ? "**gap**" : decision;
            Assert.Equal(rows.Count(r => r.Decision == decision), Cell(label));
        }

        var start = Array.FindIndex(lines, l => l.StartsWith("## Gaps", StringComparison.Ordinal));
        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        var listed = lines[(start + 1)..end]
            .Where(l => l.StartsWith("- `", StringComparison.Ordinal))
            .SelectMany(l =>
            {
                var tool = Backticked().Match(l).Groups[1].Value;
                return Backticked().Matches(l[(l.IndexOf(':', StringComparison.Ordinal) + 1)..]).Select(m => $"{tool} {m.Groups[1].Value}");
            })
            .Order(StringComparer.Ordinal)
            .ToArray();
        var marked = rows.Where(r => r.Decision == "gap").Select(r => $"{r.Tool} {r.Field}").Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(marked, listed);
    }

    // The tools' parameters come from the schemas the server really offers, so a renamed parameter shows up here.
    private static async Task<Snapshot> LoadAsync()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var parameters = tools.ToDictionary(
            t => t.Name,
            t => t.JsonSchema.TryGetProperty("properties", out var p) ? p.EnumerateObject().Select(x => x.Name).ToHashSet(StringComparer.Ordinal) : [],
            StringComparer.Ordinal);

        var toolOf = ApiCoverageTests.Rows().Select(r => (r.Id, Tool: Backticked().Match(r.Status).Groups[1].Value)).Where(r => parameters.ContainsKey(r.Tool)).ToDictionary(r => r.Id, r => r.Tool, StringComparer.Ordinal);
        var fields = File.ReadAllLines(RepoRoot.File("docs", "api-fields.tsv")).Select(l => l.Split('\t')).Select(c => new Field(c[0], c[1], c[2], c[3] == "1"));
        var compared = fields.Where(f => toolOf.ContainsKey(f.Operation)).Select(f => (Tool: toolOf[f.Operation], Field: f.Name)).Distinct().ToList();
        var unmatched = compared.Where(c => !parameters[c.Tool].Any(p => Same(p, c.Field))).ToList();
        return new Snapshot(parameters, compared, unmatched);
    }

    private static bool Same(string parameter, string field)
        => string.Equals(parameter.Replace("_", string.Empty, StringComparison.Ordinal), field.Replace("_", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    // The rows of the table: | `tool` | `field` | decision | note |
    private static List<Row> DecisionRows()
    {
        var lines = File.ReadAllLines(DocPath());
        var start = Array.FindIndex(lines, l => l.StartsWith("## Every field", StringComparison.Ordinal));
        return [.. lines[(start + 1)..]
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|', 5, StringSplitOptions.TrimEntries))
            .Select(c => new Row(c[1].Trim('`'), c[2].Trim('`'), c[3], c[4].TrimEnd('|').Trim()))];
    }

    private static string DocPath() => RepoRoot.File("docs", "API-DEPTH.md");

    [GeneratedRegex("`([A-Za-z0-9_]+)`", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Backticked();
}
