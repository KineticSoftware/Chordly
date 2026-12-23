using Chordly.Emojis;
using ModelContextProtocol;

namespace Chordly.Tests.Emojis;

/// <summary>Reading emoji from Unicode or custom-emoji text.</summary>
public class EmojiParserTests
{
    [Fact]
    public void Emoji_parser_accepts_unicode_and_custom_forms()
    {
        Assert.Equal("\U0001F44D", EmojiParser.Parse("\U0001F44D").Name);
        Assert.Null(EmojiParser.Parse("\U0001F44D").Id);

        foreach (var form in new[] { "party:123456789012345678", "<:party:123456789012345678>", "<a:party:123456789012345678>" })
        {
            var parsed = EmojiParser.Parse(form);
            Assert.Equal("party", parsed.Name);
            Assert.Equal(123456789012345678UL, parsed.Id);
        }
    }

    [Theory]
    [InlineData(":smile:")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".")]
    [InlineData(" .. ")]
    public void Emoji_parser_rejects_shortcodes_dots_and_empty_input(string input)
    {
        Assert.Throws<McpException>(() => EmojiParser.Parse(input));
    }
}
