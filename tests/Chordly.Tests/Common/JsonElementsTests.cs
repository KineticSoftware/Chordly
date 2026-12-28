using System.Text.Json;
using Chordly.Common;

namespace Chordly.Tests.Common;

public class JsonElementsTests
{
    private static readonly JsonElement s_object = JsonElement.Parse("""{"id":"5","none":null,"count":3,"inner":{"name":"a"}}""");

    [Fact]
    public void A_field_that_is_missing_or_null_has_no_value_and_no_fields()
    {
        Assert.True(s_object.Field("id"u8).HasValue());
        Assert.False(s_object.Field("none"u8).HasValue());
        Assert.False(s_object.Field("missing"u8).HasValue());
        Assert.False(s_object.Field("missing"u8).Field("name"u8).HasValue());
        Assert.False(s_object.Field("none"u8).Field("name"u8).HasValue());
        Assert.False(s_object.Field("count"u8).Field("name"u8).HasValue());
        Assert.Equal("a", s_object.Field("inner"u8).Field("name"u8).GetString());
    }

    [Theory]
    [InlineData("\"plain\"", "plain")]
    [InlineData("\"\"", "")]
    [InlineData("""  "a\nb \"c\" \u0060 \ud83c\udf89 \\" """, "a\nb \"c\" ` 🎉 \\")]
    [InlineData("\"café 🎉\"", "café 🎉")]
    public void Text_is_the_same_as_the_string_would_be(string json, string expected)
    {
        var element = JsonElement.Parse(json);
        var buffer = new char[element.MaxTextLength()];

        Assert.True(element.TryGetText(buffer, out var text));
        Assert.Equal(expected, text.ToString());
        Assert.Equal(element.GetString(), text.ToString());
    }

    [Fact]
    public void A_missing_or_null_field_has_no_text_and_a_number_is_not_text()
    {
        Assert.False(s_object.Field("missing"u8).TryGetText(new char[10], out _));
        Assert.False(s_object.Field("none"u8).TryGetText(new char[10], out _));
        Assert.Throws<InvalidOperationException>(() => s_object.Field("count"u8).TryGetText(new char[10], out _));
    }
}
