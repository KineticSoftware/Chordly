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
    private const string Root = "Chordly.Tools";

    private static readonly Type[] Types = typeof(ServiceCollectionExtensions).Assembly.GetTypes();

    [Fact]
    public void Every_tool_class_is_under_Tools_and_nothing_else_is()
    {
        var outside = Types.Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null && !InTools(t)).Select(t => t.FullName);

        // What a tool takes as an argument sits with its tool: a record, an enum or another value. Anything else with behaviour
        // of its own belongs elsewhere, and everything here is in a group's folder.
        var misplaced = Types.Where(t => InTools(t) && !t.IsNested && (t.Namespace == Root || !IsToolOrArgument(t))).Select(t => t.FullName);

        Assert.Empty(outside);
        Assert.Empty(misplaced);
    }

    [Fact]
    public void Code_outside_Tools_does_not_use_the_tools() => Assert.Empty(UsesAcross(fromTools: false));

    [Fact]
    public void One_tool_group_does_not_use_another() => Assert.Empty(UsesAcross(fromTools: true));

    /// <summary>
    /// Where a source file names something in a tool group that is not its own. A group is recognised by its namespace and by the
    /// names of what it holds, since C# also accepts a shorter form such as <c>Messages.MessageTools</c>.
    /// </summary>
    private static List<string> UsesAcross(bool fromTools)
    {
        var source = RepoRoot.File("src", "Chordly");
        var tools = Path.Combine(source, "Tools") + Path.DirectorySeparatorChar;
        var held = Types.Where(t => InTools(t) && !t.IsNested).Select(t => (t.Name, Group: t.Namespace![(Root.Length + 1)..])).ToList();
        Assert.NotEmpty(held);

        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            var inTools = file.StartsWith(tools, StringComparison.Ordinal);
            if (inTools != fromTools)
            {
                continue;
            }

            var own = inTools ? Path.GetRelativePath(tools, file).Split(Path.DirectorySeparatorChar)[0] : null;
            var code = Comment().Replace(File.ReadAllText(file), string.Empty);
            var name = Path.GetRelativePath(source, file);
            found.AddRange(ToolsNamespace().Matches(code).Where(m => m.Groups[1].Value != own).Select(m => $"{name} uses {m.Value}"));
            found.AddRange(held.Where(h => h.Group != own && Regex.IsMatch(code, $@"\b{h.Name}\b")).Select(h => $"{name} uses {h.Name}"));
        }

        return found;
    }

    private static bool IsToolOrArgument(Type type)
        => type.Name.EndsWith("Tools", StringComparison.Ordinal) || type.IsValueType || type.GetMethod("<Clone>$") is not null;

    private static bool InTools(Type type) => type.Namespace == Root || type.Namespace?.StartsWith(Root + ".", StringComparison.Ordinal) == true;

    [GeneratedRegex(@"\bChordly\.Tools\.([A-Za-z]+)")]
    private static partial Regex ToolsNamespace();

    [GeneratedRegex("//[^\r\n]*")]
    private static partial Regex Comment();
}
