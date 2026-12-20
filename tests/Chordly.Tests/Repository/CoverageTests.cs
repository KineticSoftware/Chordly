using System.Reflection;
using System.Text.RegularExpressions;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Repository;

/// <summary>
/// docs/TOOLS.md maps every public NetCord <see cref="RestClient"/> method to the tool that covers it or to a reason it is left
/// out (R-080). These tests keep that map honest when NetCord is upgraded or the doc is edited.
/// </summary>
public partial class CoverageTests
{
    private static readonly string[] Prefixes = ["Get", "Create", "Modify", "Delete", "Add", "Remove", "Send", "Search", "Find", "Bulk", "Enter", "Trigger", "Join", "Leave", "Pin", "Unpin", "Ban", "Unban", "Kick", "Guild", "Set", "Sync", "Update", "Overwrite", "Consume", "End", "Follow", "Crosspost", "Group"];

    [Fact]
    public void Every_public_rest_method_is_mapped_in_the_tools_doc()
    {
        var doc = File.ReadAllText(DocPath());
        var missing = RestMethodNames().Where(name => !doc.Contains($"`{name}`", StringComparison.Ordinal)).ToArray();

        Assert.True(missing.Length == 0, $"docs/TOOLS.md does not mention these NetCord REST methods, so they are neither covered nor explained: {string.Join(", ", missing)}");
    }

    [Fact]
    public void The_tools_doc_names_no_rest_method_that_does_not_exist()
    {
        var doc = File.ReadAllText(DocPath());
        var real = RestMethodNames().ToHashSet(StringComparer.Ordinal);
        var invented = MethodMention().Matches(doc)
            .Select(m => m.Groups[1].Value)
            .Where(name => Prefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)) && !real.Contains(name))
            .Distinct()
            .ToArray();

        Assert.True(invented.Length == 0, $"docs/TOOLS.md names methods NetCord's RestClient does not have: {string.Join(", ", invented)}");
    }

    [Fact]
    public void Every_tool_is_in_the_tools_doc_and_every_covering_tool_in_it_exists()
    {
        var lines = File.ReadAllLines(DocPath());
        var tools = ExpectedTools.Names.ToHashSet(StringComparer.Ordinal);

        // Every tool has a row in the design tables: its name in the first column.
        var designed = lines.Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => ToolName().Match(l.Split('|')[1]))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        var undocumented = tools.Where(name => !designed.Contains(name)).ToArray();
        Assert.True(undocumented.Length == 0, $"docs/TOOLS.md has no design row for: {string.Join(", ", undocumented)}");

        // The last column of the coverage table names the tool that covers each NetCord method.
        var start = Array.FindIndex(lines, l => l.StartsWith("### Covered", StringComparison.Ordinal));
        var end = Array.FindIndex(lines, start, l => l.StartsWith("### Left out", StringComparison.Ordinal));
        var named = lines[(start + 1)..end]
            .Where(l => l.StartsWith('|') && l.Contains("Async", StringComparison.Ordinal))
            .SelectMany(l => ToolName().Matches(Parenthesis().Replace(l.TrimEnd('|', ' ').Split('|')[^1], string.Empty)).Select(m => m.Groups[1].Value))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var unknown = named.Where(name => !tools.Contains(name)).ToArray();
        Assert.NotEmpty(named);
        Assert.True(unknown.Length == 0, $"The coverage table names tools that do not exist: {string.Join(", ", unknown)}");
    }

    [Fact]
    public async Task Every_tools_annotations_match_its_class_in_the_tools_doc()
    {
        // R reads and changes nothing, W changes something but is not destructive, D can destroy data (R-081, R-082).
        var classes = File.ReadAllLines(DocPath())
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|', StringSplitOptions.TrimEntries))
            .Select(cells => (Tool: ToolName().Match(cells[1]), Class: cells.FirstOrDefault(c => c is "R" or "W" or "D")))
            .Where(r => r.Tool.Success && r.Class is not null)
            .ToDictionary(r => r.Tool.Groups[1].Value, r => r.Class!, StringComparer.Ordinal);

        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());
        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        var wrong = new List<string>();
        foreach (var tool in tools)
        {
            var a = tool.ProtocolTool.Annotations;
            var actual = a?.ReadOnlyHint == true ? "R" : a?.DestructiveHint == true ? "D" : "W";
            if (!classes.TryGetValue(tool.Name, out var expected))
            {
                wrong.Add($"{tool.Name} has no class in docs/TOOLS.md");
            }
            else if (expected != actual)
            {
                wrong.Add($"{tool.Name}: doc says {expected}, annotations say {actual}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    private static IEnumerable<string> RestMethodNames()
        => typeof(RestClient)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.Name.EndsWith("Async", StringComparison.Ordinal) && !m.IsSpecialName)
            .Select(m => m.Name)
            .Distinct(StringComparer.Ordinal);

    private static string DocPath() => RepoRoot.File("docs", "TOOLS.md");

    [GeneratedRegex("`([A-Z][A-Za-z0-9]+Async)`")]
    private static partial Regex MethodMention();

    // "get_server (`include` values)": what is in brackets is an argument, not a tool.
    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parenthesis();

    [GeneratedRegex("`([a-z]+(?:_[a-z]+)+)`")]
    private static partial Regex ToolName();
}
