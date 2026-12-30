using Chordly.Emojis;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Tests.Emojis;

/// <summary>What the expression arguments may be.</summary>
public class ExpressionRulesTests
{
    [Fact]
    public void Kind_and_scope_default_to_a_server_emoji()
    {
        Assert.Equal(("emoji", "server"), ExpressionRules.ReadKind(null, null));
        Assert.Equal(("sticker", "standard"), ExpressionRules.ReadKind(" Sticker ", "STANDARD"));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("has space")]
    public void A_bad_emoji_name_is_refused(string name)
        => Assert.Throws<McpException>(() => ExpressionRules.EmojiName(name));

    [Theory]
    [InlineData("w", null, null, "name length")]
    [InlineData(null, null, " , ", "tags must hold at least one word")]
    [InlineData(null, "x", null, "description must be empty or at least 2 characters")]
    public void Sticker_fields_are_checked(string? name, string? description, string? tags, string expected)
    {
        var error = Assert.Throws<McpException>(() => ExpressionRules.StickerFields(name, description, tags));

        Assert.StartsWith(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_png_and_gif_make_a_sticker()
    {
        Assert.Equal(StickerFormat.Gif, ExpressionRules.StickerFormatOf("GIF89a......"u8.ToArray()));
        Assert.Throws<McpException>(() => ExpressionRules.StickerFormatOf([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0]));
        Assert.Throws<McpException>(() => ExpressionRules.StickerFormatOf([1, 2, 3, 4]));
    }
}
