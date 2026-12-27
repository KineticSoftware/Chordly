using System.Text;
using System.Text.Json;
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

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    [InlineData("`na`me\r\nwith`", "'na'me  with'")]
    public void A_name_is_made_safe_the_same_way_with_and_without_a_string(string name, string expected)
    {
        StringBuilder sb = new();

        MessageFormatter.AppendName(sb, name);

        Assert.Equal(expected, sb.ToString());
        Assert.Equal(expected, MessageFormatter.Name(name));
    }

    [Fact]
    public void A_fence_is_longer_than_any_run_of_backticks_inside_it()
    {
        StringBuilder sb = new();

        MessageFormatter.AppendFenced(sb, "a ```` b ``` c");

        Assert.Equal("`````a ```` b ``` c`````", sb.ToString());
    }

    [Theory]
    [InlineData("""{}""", "- (ID: ) **[unknown]** (Author ID: ) ``: ``````")]
    [InlineData(
        """{"id":"1","author":null,"timestamp":"nonsense","type":null,"content":null,"attachments":null,"message_reference":null}""",
        "- (ID: 1) **[unknown]** (Author ID: ) ``: ``````")]
    [InlineData(
        """{"id":"1","author":{"id":"2","username":"a`b\n"},"timestamp":"2026-12-15T12:00:00+00:00","type":0,"message_reference":{"message_id":"9"},"content":"caf\u00e9 \ud83c\udf89 \"x\"","attachments":[]}""",
        "- (ID: 1) **[a'b ]** (Author ID: 2) `2026-12-15T12:00:00.0000000+00:00`: ```café 🎉 \"x\"```")]
    [InlineData("""{"id":"1","type":19,"content":"","message_reference":{"message_id":null}}""", "- (ID: 1) **[unknown]** (Author ID: ) ``: ``````")]
    [InlineData(
        """{"id":"1","type":19,"content":"yes","message_reference":{"message_id":"8"},"attachments":[null,{"id":"3","filename":"c`t.png","size":2048,"content_type":null,"url":"https://a.example/?b=1\u0026c=2"}]}""",
        "- (ID: 1) **[unknown]** (Author ID: ) `` [Reply to: 8]: ```yes```\n  Attachments:\n    - (Attachment ID: ) `file` (0 B, unknown) URL: \n    - (Attachment ID: 3) `c't.png` (2.0 KB, unknown) URL: https://a.example/?b=1&c=2")]
    public void A_search_hit_is_written_whatever_fields_it_lacks(string json, string expected)
    {
        StringBuilder sb = new();

        MessageFormatter.AppendJson(sb, JsonElement.Parse(json));

        Assert.Equal(expected, sb.ToString());
    }
}
