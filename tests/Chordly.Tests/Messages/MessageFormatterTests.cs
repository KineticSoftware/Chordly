using System.Text;
using Chordly.Messages;

namespace Chordly.Tests.Messages;

/// <summary>Message text helpers.</summary>
public class MessageFormatterTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(5L * 1024 * 1024, "5.0 MB")]
    [InlineData(3L * 1024 * 1024 * 1024, "3.0 GB")]
    public void File_sizes_are_shown_in_the_largest_fitting_unit(long bytes, string expected)
    {
        System.Text.StringBuilder sb = new();
        MessageFormatter.AppendSize(sb, bytes);
        Assert.Equal(expected, sb.ToString());
    }

    [Theory]
    [InlineData("`edge", "``` `edge```")]
    [InlineData("edge`", "```edge` ```")]
    public void Fenced_text_that_starts_or_ends_with_a_backtick_is_padded_so_the_fence_stays_intact(string text, string expected)
    {
        StringBuilder sb = new();

        MessageFormatter.AppendFenced(sb, text);

        Assert.Equal(expected, sb.ToString());
    }
}
