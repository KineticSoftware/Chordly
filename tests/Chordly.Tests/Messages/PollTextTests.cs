using System.Text;
using System.Text.Json;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>How polls are written, from NetCord's objects and from Discord's JSON, which must give the same text.</summary>
public class PollTextTests
{
    private const string Answers = """
        [{"answer_id":1,"poll_media":{"text":"Yes","emoji":{"id":null,"name":"👍"}}},
         {"answer_id":2,"poll_media":{"text":"No","emoji":{"id":"750000000000000000","name":"party"}}},
         {"answer_id":4,"poll_media":{"text":"a `b`\nc"}}]
        """;

    private static string Poll(string? results, string expiry = "\"2027-01-31T17:04:39.966766+00:00\"", bool several = false, string answers = Answers)
        => $$"""{"question":{"text":"Is \"it\" on?"},"answers":{{answers}},"expiry":{{expiry}},"allow_multiselect":{{(several ? "true" : "false")}},"layout_type":1{{(results is null ? "" : $",\"results\":{results}")}}}""";

    /// <summary>Writes a poll both ways, checks that they agree and returns the text.</summary>
    private static async Task<string> WriteAsync(string poll)
    {
        var json = FakeDiscordHandler.MessageJson(7, ChannelId, string.Empty, extra: $",\"poll\":{poll}");
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", json);
        using var rest = discord.CreateClient();
        var message = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: TestContext.Current.CancellationToken);
        StringBuilder objects = new();
        StringBuilder read = new();

        PollText.Append(objects, message.Poll);
        PollText.AppendJson(read, JsonElement.Parse(json).Field("poll"u8), new char[json.Length]);

        Assert.Equal(objects.ToString(), read.ToString());
        return read.ToString();
    }

    [Fact]
    public async Task A_running_poll_shows_its_end_and_the_votes_after_each_answers_id()
        => Assert.Equal(
            "\n  Poll: `Is \"it\" on?` (ends 2027-01-31T17:04:39.9667660+00:00, one answer each)" +
            "\n    1. 👍 `Yes`: 1 vote" +
            "\n    2. party:750000000000000000 `No`: 0 votes" +
            "\n    4. ```a `b`\nc```: 12 votes",
            await WriteAsync(Poll("""{"answer_counts":[{"id":4,"count":12,"me_voted":false},{"id":1,"count":1,"me_voted":false}],"is_finalized":false}""")));

    [Fact]
    public async Task A_poll_that_is_counted_says_that_it_ended()
        => Assert.StartsWith(
            "\n  Poll: `Is \"it\" on?` (ended 2027-01-31T17:04:39.9667660+00:00, several answers allowed, final votes)\n    1. 👍 `Yes`: 0 votes",
            await WriteAsync(Poll("""{"answer_counts":[],"is_finalized":true}""", several: true)),
            StringComparison.Ordinal);

    [Fact]
    public async Task Votes_that_discord_did_not_send_are_unknown_and_not_none()
    {
        var text = await WriteAsync(Poll(null, expiry: "null"));

        Assert.StartsWith("\n  Poll: `Is \"it\" on?` (no end, one answer each, votes unknown)\n    1. 👍 `Yes`\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0 votes", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"poll":null}""")]
    public void A_message_without_a_poll_adds_nothing(string message)
    {
        StringBuilder sb = new();

        PollText.Append(sb, null);
        PollText.AppendJson(sb, JsonElement.Parse(message).Field("poll"u8), new char[64]);

        Assert.Equal(string.Empty, sb.ToString());
        Assert.False(PollText.Contains(JsonElement.Parse(message).Field("poll"u8), "x"));
    }

    [Theory]
    [InlineData("""{"answers":null}""")]
    [InlineData("""{"answers":[{}]}""")]
    [InlineData("""{"answers":[{"poll_media":{"text":null}}],"results":{"answer_counts":null}}""")]
    public void Missing_parts_are_left_out(string poll)
    {
        StringBuilder sb = new();

        PollText.AppendJson(sb, JsonElement.Parse(poll), new char[64]);

        Assert.StartsWith("\n  Poll:  (no end, one answer each", sb.ToString(), StringComparison.Ordinal);
        Assert.False(PollText.Contains(JsonElement.Parse(poll), "x"));
    }

    [Theory]
    [InlineData("IS \"IT\"", true)]
    [InlineData("no", true)]
    [InlineData("party", false)] // an emoji's name
    [InlineData("pear", false)]
    public void The_question_and_the_answers_are_searched(string wanted, bool found)
        => Assert.Equal(found, PollText.Contains(JsonElement.Parse(Poll(null)), wanted));

    [Fact]
    public async Task Polls_allocate_nothing_beyond_the_builder_from_objects_or_JSON()
    {
        var poll = Poll("""{"answer_counts":[{"id":1,"count":1200,"me_voted":false},{"id":4,"count":3400,"me_voted":false}],"is_finalized":false}""");
        var json = "[" + string.Join(',', Enumerable.Range(1, 100).Select(i =>
            FakeDiscordHandler.MessageJson((ulong)(900000000000000000 + i), ChannelId, string.Empty, extra: $",\"poll\":{poll}"))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", json);
        using var rest = discord.CreateClient();
        var messages = await rest.GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(100).ToListAsync(TestContext.Current.CancellationToken);
        var page = JsonElement.Parse(json);
        StringBuilder sb = new(64 * 1024);

        var objects = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            MessageFormatter.AppendAll(sb, messages);
        });
        var read = AllocationMeter.PerCall(() =>
        {
            sb.Clear();
            foreach (var message in page.EnumerateArray())
            {
                MessageFormatter.AppendJson(sb, message);
            }
        });
        var searched = AllocationMeter.PerCall(() =>
        {
            foreach (var message in page.EnumerateArray())
            {
                Assert.False(PollText.Contains(message.Field("poll"u8), "pear"));
            }
        });

        Assert.Contains("1. 👍 `Yes`: 1200 votes", sb.ToString(), StringComparison.Ordinal);
        Assert.True(objects <= 64, $"AppendAll(100 polls) allocated {objects} bytes per call");
        Assert.True(read <= 64, $"AppendJson(100 polls) allocated {read} bytes per call");
        Assert.True(searched <= 64, $"Contains(100 polls) allocated {searched} bytes per call");
    }
}
