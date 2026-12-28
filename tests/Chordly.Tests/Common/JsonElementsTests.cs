using System.Text;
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
        Assert.Equal($"<{expected}", Appended(element));
    }

    [Fact]
    public void A_missing_or_null_field_has_no_text_and_a_number_is_not_text()
    {
        Assert.False(s_object.Field("missing"u8).TryGetText(new char[10], out _));
        Assert.False(s_object.Field("none"u8).TryGetText(new char[10], out _));
        Assert.Throws<InvalidOperationException>(() => s_object.Field("count"u8).TryGetText(new char[10], out _));
    }

    [Fact]
    public void Adding_a_missing_or_null_field_to_a_builder_adds_nothing()
    {
        Assert.Equal("<", Appended(s_object.Field("missing"u8)));
        Assert.Equal("<", Appended(s_object.Field("none"u8)));
    }

    [Theory]
    [InlineData("\"General\"", "ENER", true)]
    [InlineData("\"General\"", "", true)]
    [InlineData("\"General\"", "generals", false)]
    [InlineData("""  "Caf\u00e9 \ud83c\udf89" """, "É 🎉", true)]
    [InlineData("""  "Caf\u00e9" """, "u00e9", false)]
    [InlineData("null", "null", false)]
    public void Text_is_looked_for_without_regard_to_case_and_after_escapes(string json, string wanted, bool found)
        => Assert.Equal(found, JsonElement.Parse(json).ContainsText(wanted));

    [Fact]
    public void Text_as_a_string_is_null_when_there_is_no_value()
    {
        Assert.Equal("5", s_object.Field("id"u8).TextOrNull());
        Assert.Null(s_object.Field("none"u8).TextOrNull());
        Assert.Null(s_object.Field("missing"u8).TextOrNull());
    }

    [Theory]
    [InlineData("\"18446744073709551615\"", ulong.MaxValue)]
    [InlineData("\"0\"", 0)]
    [InlineData("5", 5)]
    public void An_id_is_read_from_a_string_or_a_number(string json, ulong expected)
        => Assert.Equal(expected, JsonElement.Parse(json).GetId());

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"5a\"")]
    [InlineData("\"-5\"")]
    [InlineData("null")]
    public void What_is_not_an_id_is_refused(string json)
        => Assert.Throws<FormatException>(() => JsonElement.Parse(json).GetId());

    private static string Appended(JsonElement element)
    {
        var sb = new StringBuilder("<");
        element.AppendTextTo(sb);
        return sb.ToString();
    }
}
