using System.Net;
using System.Text;
using System.Text.Json;
using Chordly.Benchmarks.Harness;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

public class ChannelSearchTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Page(int first, int count, string content = "hello")
        => "[" + string.Join(',', Enumerable.Range(first, count).Select(i => FakeDiscordHandler.MessageJson(1_000_000 - (ulong)i, ChannelId, $"{content} {i}"))) + "]";

    /// <summary>A channel with this many messages, which answers with the page asked for.</summary>
    private static FakeDiscordHandler Channel(int messages)
        => new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", request =>
        {
            var before = request.PathAndQuery.Split("&before=") is [_, var id] ? 1_000_000 - int.Parse(id, System.Globalization.CultureInfo.InvariantCulture) + 1 : 0;
            return (HttpStatusCode.OK, Page(before, Math.Clamp(messages - before, 0, 100)));
        });

    private static Task<string> SearchAsync(FakeDiscordHandler discord, string text, int maxMessages)
        => ChannelSearch.RunAsync(discord.CreateClient(), new(ChannelId), text, maxMessages, Token);

    [Fact]
    public async Task The_answer_is_the_one_the_messages_give_as_objects()
    {
        // The made-up server's messages have replies, files, line breaks, emoji and escaped characters.
        using var rest = CannedDiscord.CreateClient();
        var messages = await rest.GetMessagesAsync(Fixtures.ChannelId, new PaginationProperties<ulong> { BatchSize = 100 }).Take(1000).ToListAsync(Token);
        var matches = messages.Where(m => m.Content.Contains(MessageFixtures.Searched, StringComparison.OrdinalIgnoreCase)).ToList();
        var expected = new StringBuilder($"**Found {matches.Count} matching messages (scanned 1000):** \n");
        MessageFormatter.AppendAll(expected, matches);

        var text = await ChannelSearch.RunAsync(rest, new(Fixtures.ChannelId), MessageFixtures.Searched, 1000, Token);

        Assert.InRange(matches.Count, 200, 500);
        Assert.Contains("[Reply to: ", text, StringComparison.Ordinal);
        Assert.Contains("Attachments:", text, StringComparison.Ordinal);
        Assert.Equal(expected.ToString(), text);
    }

    [Theory]
    [InlineData(0, 500, 0, 1)]
    [InlineData(1, 500, 1, 1)]
    [InlineData(99, 500, 99, 1)]
    [InlineData(100, 500, 100, 2)] // a full page may have more before it
    [InlineData(250, 500, 250, 3)]
    [InlineData(250, 200, 200, 2)]
    [InlineData(250, 150, 150, 2)]
    [InlineData(250, 100, 100, 1)]
    [InlineData(250, 1, 1, 1)]
    public async Task It_reads_pages_until_the_limit_or_the_start_of_the_channel(int inChannel, int limit, int scanned, int requests)
    {
        var discord = Channel(inChannel);

        var none = await SearchAsync(discord, "pear", limit);

        Assert.Equal($"No messages containing 'pear' in the {scanned} most recent messages.", none);
        Assert.Equal(requests, discord.Requests.Count);
        Assert.EndsWith("/messages?limit=100", discord.Requests[0].PathAndQuery, StringComparison.Ordinal);
        for (var i = 1; i < requests; i++)
        {
            Assert.EndsWith($"/messages?limit=100&before={1_000_001 - (i * 100)}", discord.Requests[i].PathAndQuery, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Matches_ignore_case_come_newest_first_and_stop_at_the_limit()
    {
        // The search ends inside the second page.
        var text = await SearchAsync(Channel(300), "HELLO 12", 125);

        var lines = text.Split('\n');
        Assert.Equal("**Found 6 matching messages (scanned 125):** ", lines[0]);
        Assert.Equal(["hello 12", "hello 120", "hello 121", "hello 122", "hello 123", "hello 124"], lines[1..].Select(l => l.Split("```")[1]));
    }

    [Fact]
    public void Text_is_compared_with_its_escapes_resolved_and_a_message_without_text_does_not_match()
    {
        using var search = new ChannelSearch("say \"é\"");

        var next = search.Add(JsonElement.Parse("""[{"id":"4","content":"Say \"\u00c9\" now"},{"id":"3","content":null},{"id":"2"},{"id":"1","content":"say e"}]"""), 500);

        Assert.Null(next);
        Assert.Equal(4, search.Scanned);
        Assert.Equal(1, search.Found);
        Assert.Contains("(ID: 4)", search.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Forwarded_text_matches_and_a_snapshot_without_a_reference_does_not()
    {
        using var search = new ChannelSearch("apple");

        search.Add(
            JsonElement.Parse("""
                [{"id":"5","content":"","message_reference":{"type":1},"message_snapshots":[{"message":{"content":"pear"}},{"message":{"content":"An APPLE"}}]},
                 {"id":"4","content":"","message_reference":{"type":1},"message_snapshots":[{"message":{"content":"pear"}}]},
                 {"id":"3","content":"","message_reference":{"type":1},"message_snapshots":[{},{"message":{"content":null}}]},
                 {"id":"2","content":"","message_snapshots":[{"message":{"content":"apple"}}]},
                 {"id":"1","content":"apple","message_reference":{"message_id":"0"}}]
                """),
            500);

        Assert.Equal(2, search.Found);
        var text = search.ToText();
        Assert.Contains("(ID: 5)", text, StringComparison.Ordinal);
        Assert.Contains("Forwarded message (original author unknown): ```An APPLE```", text, StringComparison.Ordinal);
        Assert.Contains("(ID: 1)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_question_and_the_answers_of_a_poll_match_and_the_poll_is_shown()
    {
        using var search = new ChannelSearch("apple");

        search.Add(
            JsonElement.Parse("""
                [{"id":"3","content":"","poll":{"question":{"text":"An APPLE?"},"answers":[]}},
                 {"id":"2","content":"","poll":{"question":{"text":"What?"},"answers":[{"answer_id":1,"poll_media":{"text":"Pear"}},{"answer_id":2,"poll_media":{"text":"Apple"}}]}},
                 {"id":"1","content":"","poll":{"question":{"text":"What?"},"answers":[{"answer_id":1,"poll_media":{"text":"Pear"}}]}}]
                """),
            500);

        Assert.Equal(2, search.Found);
        var text = search.ToText();
        Assert.Contains("(ID: 3)", text, StringComparison.Ordinal);
        Assert.Contains("Poll: `An APPLE?`", text, StringComparison.Ordinal);
        Assert.Contains("\n    2. `Apple`", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_time_shown_is_the_one_in_the_message_id()
    {
        var sent = new DateTimeOffset(2026, 12, 15, 12, 30, 15, 250, TimeSpan.Zero);
        using var search = new ChannelSearch("hi");

        search.Add(JsonElement.Parse($$"""[{"id":"{{NetCord.Snowflake.Create(sent)}}","content":"hi","timestamp":"2020-01-01T00:00:00+00:00"}]"""), 500);

        Assert.Contains("`2026-12-15T12:30:15.2500000+00:00`", search.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_answer_with_no_body_is_an_error_and_not_the_start_of_the_channel()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", string.Empty);

        await Assert.ThrowsAsync<JsonException>(() => SearchAsync(discord, "hello", 500));
    }

    [Fact]
    public async Task Cancelling_stops_a_page_request_that_is_under_way()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        // The page is not full: after a full one the search looks at the token itself, whether the request had it or not.
        var discord = Channel(3);
        discord.Override = _ =>
        {
            cancel.Cancel();
            return null;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ChannelSearch.RunAsync(discord.CreateClient(), new(ChannelId), "hello", 500, cancel.Token));
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_search_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var discord = Channel(3);
        discord.Override = _ => FakeDiscordHandler.LimitUsedUp();
        using var rest = discord.CreateClient();
        await rest.GetMessagesAsync(ChannelId).ToListAsync(cancel.Token);

        var search = ChannelSearch.RunAsync(rest, new(ChannelId), "hello", 500, cancel.Token);

        // The fake answers at once, so a search that is not held back has already sent its request, and the limit lasts an hour.
        Assert.False(search.IsCompleted);
        Assert.Single(discord.Requests);
        await cancel.CancelAsync();

        // Bounded, so a request that does not listen to the token fails here instead of waiting out the hour.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search.WaitAsync(TimeSpan.FromSeconds(10), Token));
    }
}
