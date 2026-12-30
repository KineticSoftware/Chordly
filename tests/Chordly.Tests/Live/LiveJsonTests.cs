using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

public class LiveJsonTests
{
    private static readonly JsonNode s_answer = JsonNode.Parse("""{"name":"x","off":false,"none":null,"list":[{"id":"7","type":2}]}""")!;

    [Theory]
    [InlineData("name", "x")]
    [InlineData("off", "false")]
    [InlineData("none", null)]
    [InlineData("missing", null)]
    [InlineData("list.0.type", "2")]
    [InlineData("list.1.type", null)]
    [InlineData("name.deeper", null)]
    public void A_field_is_read_by_its_path(string path, string? expected) => Assert.Equal(expected, LiveJson.Text(s_answer, path));

    [Theory]
    [InlineData("name", "x", null)]
    [InlineData("none", null, null)]
    [InlineData("name", "y", "Discord has something else for name.")]
    [InlineData("off", "true", "Discord has false for off.")]
    [InlineData("missing", "x", "Discord has nothing for missing.")]
    public void A_wrong_field_is_named_without_its_text(string path, string? value, string? expected)
        => Assert.Equal(expected, LiveJson.Differs(s_answer, [(path, value)]));

    [Fact]
    public void An_item_is_found_by_its_ID()
    {
        Assert.Equal("2", LiveJson.Text(LiveJson.WithId(s_answer["list"], "7"), "type"));
        Assert.Null(LiveJson.WithId(s_answer["list"], "8"));
        Assert.Null(LiveJson.WithId(null, "7"));
    }
}
