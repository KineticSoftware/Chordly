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

    [Fact]
    public void Folders_do_not_depend_on_each_other_in_a_circle()
    {
        var graph = FolderDependencies();
        var finished = new HashSet<string>();
        var trail = new List<string>();

        string? Circle(string folder)
        {
            if (trail.Contains(folder))
            {
                return string.Join(" -> ", trail.SkipWhile(f => f != folder).Append(folder));
            }

            if (finished.Contains(folder))
            {
                return null;
            }

            trail.Add(folder);
            var circle = graph.GetValueOrDefault(folder)?.Select(Circle).FirstOrDefault(c => c is not null);
            trail.Remove(folder);
            finished.Add(folder);
            return circle;
        }

        Assert.Null(graph.Keys.Order(StringComparer.Ordinal).Select(Circle).FirstOrDefault(c => c is not null));
    }

    // Hosting puts the application together, so it knows every feature and no feature knows it.
    [Fact]
    public void Only_the_start_up_code_uses_Hosting()
        => Assert.Empty(FolderDependencies().Where(d => d.Value.Contains("Hosting")).Select(d => d.Key));

    /// <summary>
    /// Which top-level folders of the source each one uses. C# needs a namespace named to reach into another folder, so those are
    /// what is read. Program.cs sits above the folders and is left out.
    /// </summary>
    private static Dictionary<string, SortedSet<string>> FolderDependencies()
    {
        var source = RepoRoot.File("src", "Chordly");
        var folders = Directory.GetDirectories(source).Select(d => Path.GetFileName(d)).Where(f => f is not ("obj" or "bin")).ToList();
        var named = new Regex($@"\busing (?:static )?Chordly\.(\w+)|(?<![\w.])(?:Chordly\.)?({string.Join('|', folders)})\.[A-Z]");

        var graph = new Dictionary<string, SortedSet<string>>();
        foreach (var folder in folders)
        {
            var uses = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(Path.Combine(source, folder), "*.cs", SearchOption.AllDirectories))
            {
                var code = Comment().Replace(File.ReadAllText(file), string.Empty);
                uses.UnionWith(named.Matches(code).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value));
            }

            uses.Remove(folder);
            graph[folder] = uses;
        }

        return graph;
    }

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
