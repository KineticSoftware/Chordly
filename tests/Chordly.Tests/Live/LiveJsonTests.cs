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

    [Theory]
    [InlineData("""{"a":1,"b":"x"}""", """{"a":1}""", null)]
    [InlineData("""{"a":1}""", """{"a":2}""", "a is 1, not 2")]
    [InlineData("""{}""", """{"a":2}""", "a is null, not 2")]
    [InlineData("""{"a":{"b":true}}""", """{"a":{"b":false}}""", "a.b is true, not false")]
    [InlineData("""{"a":[{"b":1,"id":"7"}]}""", """{"a":[{"b":1}]}""", null)]
    [InlineData("""{"a":[{"b":1}]}""", """{"a":[{"b":2}]}""", "a[0].b is 1, not 2")]
    [InlineData("""{"a":[1,2]}""", """{"a":[1]}""", "a is [1,2], not [1]")]
    [InlineData("""{"a":""}""", """{"a":null}""", null)]
    [InlineData("""{"a":null}""", """{"a":null}""", null)]
    [InlineData("""{}""", """{"a":null}""", null)]
    [InlineData("""{"a":"x"}""", """{"a":null}""", "a is \"x\", not null")]
    [InlineData("""{"a":0}""", """{"a":null}""", "a is 0, not null")]
    [InlineData("null", """{"a":1}""", "the answer is null, not {\"a\":1}")]
    public void The_first_field_that_differs_is_named(string actual, string expected, string? difference)
        => Assert.Equal(difference, LiveJson.Difference(JsonNode.Parse(actual), JsonNode.Parse(expected)));

    [Fact]
    public void Text_outside_ASCII_is_compared_as_text()
        => Assert.Null(LiveJson.Difference(JsonNode.Parse("""{"emoji_name":"\ud83d\udc4d"}"""), new JsonObject { ["emoji_name"] = "👍" }));
}
