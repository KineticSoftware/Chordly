using System.Text.Json;
using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>How the live run finds tool parameters that it never used.</summary>
public class LiveCoverageTests
{
    private const string Schema = """
        {
          "type": "object",
          "properties": {
            "name": { "type": "string" },
            "tags": { "type": ["array", "null"], "items": { "type": "object", "properties": { "label": { "type": "string" }, "emoji": { "type": "string" } } } }
          }
        }
        """;

    private static readonly (string Name, JsonElement Schema)[] s_tools = [("save_thing", JsonElement.Parse(Schema))];

    private static readonly Dictionary<string, string> s_none = [];

    [Fact]
    public void A_schema_gives_its_parameters_and_those_inside_its_lists()
        => Assert.Equal(
            ["save_thing.name", "save_thing.tags", "save_thing.tags[].label", "save_thing.tags[].emoji"],
            LiveCoverage.Parameters("save_thing", s_tools[0].Schema));

    [Fact]
    public void What_a_run_left_out_and_what_is_inside_it_is_no_problem()
    {
        LiveCoverage coverage = new();
        coverage.Used("save_thing", [("name", "a")]);
        coverage.LeaveOut("save_thing.tags");

        Assert.Empty(coverage.Problems(s_tools, s_none));
    }

    [Fact]
    public void Nothing_is_wrong_when_every_parameter_was_used()
    {
        var coverage = new LiveCoverage();
        coverage.Used("save_thing", [("name", "a"), ("tags", new object[] { new { label = "x" }, new { emoji = "y" } })]);

        Assert.Empty(coverage.Problems(s_tools, s_none));
    }

    [Fact]
    public void A_parameter_that_was_left_out_or_had_no_value_is_named()
    {
        var coverage = new LiveCoverage();
        coverage.Used("save_thing", [("name", null), ("tags", new[] { new { label = "x", emoji = (string?)null } })]);

        Assert.Equal(
            [("save_thing.name", "No call that worked used it."), ("save_thing.tags[].emoji", "No call that worked used it.")],
            coverage.Problems(s_tools, s_none));
    }

    [Fact]
    public void A_tool_that_was_never_called_is_named_with_all_its_parameters()
        => Assert.Equal(5, new LiveCoverage().Problems(s_tools, s_none).Count);

    [Theory]
    [InlineData("save_thing")]
    [InlineData("save_thing.tags")]
    public void An_exception_covers_what_is_inside_it(string excused)
    {
        var coverage = new LiveCoverage();
        if (excused != "save_thing")
        {
            coverage.Used("save_thing", [("name", "a")]);
        }

        Assert.Empty(coverage.Problems(s_tools, new Dictionary<string, string> { [excused] = "why" }));
    }

    [Fact]
    public void An_exception_does_not_cover_a_parameter_that_only_starts_with_its_name()
    {
        var coverage = new LiveCoverage();
        coverage.Used("save_thing", [("name", "a")]);

        var problems = coverage.Problems([("save_thing", JsonElement.Parse("""{ "properties": { "name": {}, "tag": {}, "tagIds": {} } }"""))], new Dictionary<string, string> { ["save_thing.tag"] = "why" });

        Assert.Equal([("save_thing.tagIds", "No call that worked used it.")], problems);
    }

    [Fact]
    public void An_exception_that_is_not_needed_is_named()
    {
        var coverage = new LiveCoverage();
        coverage.Used("save_thing", [("name", "a"), ("tags", new[] { new { label = "x", emoji = "y" } })]);

        Assert.Equal(
            [("save_thing.gone", "It has an exception and does not exist."), ("save_thing.name", "It is used, so it needs no exception.")],
            coverage.Problems(s_tools, new Dictionary<string, string> { ["save_thing.name"] = "why", ["save_thing.gone"] = "why" }));
    }

    [Fact]
    public async Task Every_exception_names_a_real_tool_or_parameter_and_says_why()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());
        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var known = tools.SelectMany(tool => LiveCoverage.Parameters(tool.Name, tool.JsonSchema).Prepend(tool.Name)).ToHashSet(StringComparer.Ordinal);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join('\n', known));

        Assert.All(LiveCoverage.Exceptions, exception =>
        {
            Assert.Contains(exception.Key, known);
            Assert.NotEmpty(exception.Value);
        });
        Assert.Contains("save_channel.name", known);
    }
}
