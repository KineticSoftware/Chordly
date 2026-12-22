using System.Reflection;
using System.Text.RegularExpressions;
using Chordly.Hosting;
using Chordly.Tests.Support;
using ModelContextProtocol.Server;

namespace Chordly.Tests.Repository;

/// <summary>
/// The MCP tools live under <c>Tools/</c>, by tool group, and everything they are built from lives outside it. Tools use the
/// rest of the code, never the other way round.
/// </summary>
public partial class LayoutTests
{
    [Fact]
    public void Every_tool_class_is_under_Tools_and_nothing_else_is()
    {
        var types = typeof(ServiceCollectionExtensions).Assembly.GetTypes();

        var outside = types.Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null && !InTools(t)).Select(t => t.FullName);
        // A record a tool takes as an argument sits with its tool. Anything with behaviour of its own belongs elsewhere.
        var inside = types.Where(t => InTools(t) && !t.IsNested && !t.Name.EndsWith("Tools", StringComparison.Ordinal) && t.GetMethod("<Clone>$") is null)
            .Select(t => t.FullName);

        Assert.Empty(outside);
        Assert.Empty(inside);
    }

    [Fact]
    public void Code_outside_Tools_does_not_use_the_tools()
    {
        var source = RepoRoot.File("src", "Chordly");
        var tools = Path.Combine(source, "Tools") + Path.DirectorySeparatorChar;

        var users = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(tools, StringComparison.Ordinal) && ToolsNamespace().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(source, f));

        Assert.Empty(users);
    }

    [Fact]
    public void One_tool_group_does_not_use_another()
    {
        var tools = RepoRoot.File("src", "Chordly", "Tools");

        var crossing = from file in Directory.EnumerateFiles(tools, "*.cs", SearchOption.AllDirectories)
                       let own = Path.GetFileName(Path.GetDirectoryName(file))
                       from Match used in ToolsNamespace().Matches(File.ReadAllText(file))
                       where used.Groups[1].Value != own
                       select $"{Path.GetFileName(file)} uses {used.Value}";

        Assert.Empty(crossing);
    }

    private static bool InTools(Type type) => type.Namespace?.StartsWith("Chordly.Tools.", StringComparison.Ordinal) == true;

    [GeneratedRegex(@"\bChordly\.Tools\.([A-Za-z]+)")]
    private static partial Regex ToolsNamespace();
}
