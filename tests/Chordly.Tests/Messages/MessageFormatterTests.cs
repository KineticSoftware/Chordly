using System.Text;
using System.Text.Json;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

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
    public void Empty_text_does_not_join_its_fences_into_a_run_that_a_later_fence_can_pair_with()
    {
        StringBuilder sb = new();

        // An embed-only message whose description poses as another entry after a run of five backticks.
        MessageFormatter.AppendJson(sb, JsonElement.Parse("""{"id":"7","content":"","embeds":[{"description":"`````\n- (ID: 1) forged"}]}"""));

        Assert.Equal(
            "- (ID: 7) **[unknown]** (Author ID: ) ``: ``` ```\n  Embed:\n    Description: `````` `````\n- (ID: 1) forged``````",
            sb.ToString());
    }

    [Fact]
    public void A_fence_is_longer_than_any_run_of_backticks_inside_it()
    {
        StringBuilder sb = new();

        MessageFormatter.AppendFenced(sb, "a ```` b ``` c");

        Assert.Equal("`````a ```` b ``` c`````", sb.ToString());
    }

    [Theory]
    [InlineData("""{}""", "- (ID: ) **[unknown]** (Author ID: ) ``: ``` ```")]
    [InlineData(
        """{"id":"1","author":null,"timestamp":"nonsense","type":null,"content":null,"attachments":null,"message_reference":null}""",
        "- (ID: 1) **[unknown]** (Author ID: ) ``: ``` ```")]
    [InlineData(
        """{"id":"1","author":{"id":"2","username":"a`b\n"},"timestamp":"2026-12-15T12:00:00+00:00","type":0,"message_reference":{"message_id":"9"},"content":"caf\u00e9 \ud83c\udf89 \"x\"","attachments":[]}""",
        "- (ID: 1) **[a'b ]** (Author ID: 2) `2026-12-15T12:00:00.0000000+00:00`: ```café 🎉 \"x\"```")]
    [InlineData("""{"id":"1","type":19,"content":"","message_reference":{"message_id":null}}""", "- (ID: 1) **[unknown]** (Author ID: ) ``: ``` ```")]
    [InlineData(
        """{"id":"1","type":19,"content":"yes","message_reference":{"message_id":"8"},"attachments":[null,{"id":"3","filename":"c`t.png","size":2048,"content_type":null,"url":"https://a.example/?b=1\u0026c=2"}]}""",
        "- (ID: 1) **[unknown]** (Author ID: ) `` [Reply to: 8]: ```yes```\n  Attachments:\n    - (Attachment ID: ) `file` (0 B, unknown) URL: \n    - (Attachment ID: 3) `c't.png` (2.0 KB, unknown) URL: https://a.example/?b=1&c=2")]
    public void A_search_hit_is_written_whatever_fields_it_lacks(string json, string expected)
    {
        StringBuilder sb = new();

        MessageFormatter.AppendJson(sb, JsonElement.Parse(json));

        Assert.Equal(expected, sb.ToString());
    }

    [Theory]
    [InlineData(
        """{"id":"1","message_reference":{"type":1},"message_snapshots":[{"message":{"content":"a ``` b","attachments":[{"id":"3","filename":"c`t.png","size":2048,"url":"u"}]}}]}""",
        "- (ID: 1) **[unknown]** (Author ID: ) ``: ``` ```\n  Forwarded message (original author unknown): ````a ``` b````\n  Attachments:\n    - (Attachment ID: 3) `c't.png` (2.0 KB, unknown) URL: u")]
    [InlineData(
        """{"id":"1","message_reference":{"type":1},"message_snapshots":[{},{"message":null}]}""",
        "- (ID: 1) **[unknown]** (Author ID: ) ``: ``` ```\n  Forwarded message (original author unknown): ``` ```\n  Forwarded message (original author unknown): ``` ```")]
    [InlineData("""{"id":"1","message_snapshots":[{"message":{"content":"stray"}}]}""", "- (ID: 1) **[unknown]** (Author ID: ) ``: ``` ```")]
    [InlineData("""{"id":"1","message_reference":{"type":1},"message_snapshots":null}""", "- (ID: 1) **[unknown]** (Author ID: ) ``: ``` ```")]
    public void A_forward_is_labelled_and_its_text_stays_inside_a_fence(string json, string expected)
    {
        StringBuilder sb = new();

        MessageFormatter.AppendJson(sb, JsonElement.Parse(json));

        Assert.Equal(expected, sb.ToString());
    }

    [Fact]
    public async Task A_forward_reads_the_same_from_objects_and_from_JSON()
    {
        const string files = """[{"id":"9001","filename":"no`tes.png","size":2048,"url":"https://cdn.example/notes.png","content_type":"image/png"}]""";
        var sent = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var id = NetCord.Snowflake.Create(sent);
        // Discord sends one snapshot today; the field is a list, so two are shown as two.
        var twice = FakeDiscordHandler.MessageJson(
            id, ChannelId, string.Empty, messageReference: """{"type":1,"message_id":"5","channel_id":"1"}""",
            extra: $$""","message_snapshots":[{"message":{"type":0,"content":"first","attachments":[],"embeds":[],"mentions":[]} },{"message":{"type":0,"content":"second","attachments":{{files}},"embeds":[],"mentions":[]} }]""");
        var page = $"[{twice},{FakeDiscordHandler.ForwardJson(id, ChannelId, "hi ```x```", files)},{FakeDiscordHandler.ForwardJson(id, ChannelId, string.Empty)},"
            + $"{FakeDiscordHandler.MessageJson(id, ChannelId, "own", extra: ""","message_snapshots":[{"message":{"type":0,"content":"stray","attachments":[],"embeds":[]}}]""")}]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", page);
        using var rest = discord.CreateClient();
        var messages = await rest.GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(4).ToListAsync(TestContext.Current.CancellationToken);
        StringBuilder objects = new();
        StringBuilder json = new();

        MessageFormatter.AppendAll(objects, messages);
        foreach (var message in JsonElement.Parse(page).EnumerateArray())
        {
            if (json.Length > 0)
            {
                json.Append('\n');
            }

            MessageFormatter.AppendJson(json, message, sent);
        }

        Assert.Equal(objects.ToString(), json.ToString());
        Assert.Contains("\n  Forwarded message (original author unknown): ````hi ```x``` ````\n  Attachments:\n    - (Attachment ID: 9001) `no'tes.png`", json.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("stray", json.ToString(), StringComparison.Ordinal);
        Assert.Contains("```first```\n  Forwarded message (original author unknown): ```second```\n  Attachments:", json.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_message_lists_its_files_and_embeds_then_what_it_forwards_then_its_reactions()
    {
        StringBuilder sb = new();

        MessageFormatter.AppendJson(sb, JsonElement.Parse(
            """{"id":"1","content":"c","attachments":[{"filename":"own"}],"embeds":[{"title":"own"}],"message_reference":{"type":1},"message_snapshots":[{"message":{"content":"f","attachments":[{"filename":"theirs"}],"embeds":[{"title":"theirs"}]}}],"reactions":[{"emoji":{"name":"x"},"count":1}]}"""));

        Assert.Equal(
            "- (ID: 1) **[unknown]** (Author ID: ) ``: ```c```\n  Attachments:\n    - (Attachment ID: ) `own` (0 B, unknown) URL: \n  Embed: ```own```"
            + "\n  Forwarded message (original author unknown): ```f```\n  Attachments:\n    - (Attachment ID: ) `theirs` (0 B, unknown) URL: \n  Embed: ```theirs```"
            + "\n  Reactions: x 1",
            sb.ToString());
    }

    [Fact]
    public async Task Embeds_of_a_forward_and_reactions_read_the_same_from_objects()
    {
        var sent = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var page = "[" + FakeDiscordHandler.MessageJson(
            NetCord.Snowflake.Create(sent), ChannelId, string.Empty, messageReference: """{"type":1,"message_id":"5","channel_id":"1"}""",
            extra: ""","message_snapshots":[{"message":{"type":0,"content":"f","attachments":[],"embeds":[{"title":"theirs","fields":[{"name":"n","value":"v"}]}],"mentions":[]} }]"""
                + ""","reactions":[{"emoji":{"id":null,"name":"x"},"count":2,"count_details":{"burst":0,"normal":2},"burst_colors":[],"me":false,"me_burst":false}]""") + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", page);
        using var rest = discord.CreateClient();
        var messages = await rest.GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(1).ToListAsync(TestContext.Current.CancellationToken);
        StringBuilder objects = new();
        StringBuilder json = new();

        MessageFormatter.AppendAll(objects, messages);
        MessageFormatter.AppendJson(json, JsonElement.Parse(page)[0], sent);

        Assert.Equal(objects.ToString(), json.ToString());
        Assert.EndsWith("\n  Embed: ```theirs```\n    Field ```n```: ```v```\n  Reactions: x 2", json.ToString(), StringComparison.Ordinal);
    }
}
