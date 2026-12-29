using System.Text;
using System.Text.Json;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>The answers that show messages.</summary>
public class MessageListTextTests
{
    private static async Task<List<RestMessage>> MessagesAsync()
    {
        var reference = $$"""{"message_id":"1","channel_id":"{{ChannelId}}"}""";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages",
            $"[{FakeDiscordHandler.MessageJson(4, ChannelId, "second reply", type: 19, messageReference: reference)},{FakeDiscordHandler.MessageJson(3, ChannelId, "Apples")},"
            + $"{FakeDiscordHandler.MessageJson(2, ChannelId, "first reply", type: 19, messageReference: reference)}]");
        return await discord.CreateClient().GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(3).ToListAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData(4, 3, 2)]
    [InlineData(2, 3, 4)]
    [InlineData(3, 2, 4)]
    [InlineData(4, 2, 3)]
    public void A_history_is_newest_first_whatever_order_Discord_sends(params int[] ids)
    {
        var page = "[" + string.Join(',', ids.Select(id => FakeDiscordHandler.MessageJson((ulong)id, ChannelId, $"text {id}"))) + "]";

        var lines = MessageListText.History(JsonElement.Parse(page)).Split('\n');

        Assert.Equal("**Retrieved 3 messages:** ", lines[0]);
        Assert.Equal(["text 4", "text 3", "text 2"], lines[1..].Select(l => l.Split("```")[1]));
    }

    [Fact]
    public void A_history_shows_the_time_in_the_message_id()
    {
        var sent = new DateTimeOffset(2026, 12, 15, 12, 30, 15, 250, TimeSpan.Zero);

        var text = MessageListText.History(JsonElement.Parse($$"""[{"id":"{{NetCord.Snowflake.Create(sent)}}","content":"hi","timestamp":"2020-01-01T00:00:00+00:00"}]"""));

        Assert.Contains("`2026-12-15T12:30:15.2500000+00:00`", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Replies_are_listed_oldest_first()
    {
        var text = MessageListText.Replies(await MessagesAsync(), new(1));

        Assert.StartsWith("**Found 2 replies (scanned 3 messages):** \n", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("first reply", StringComparison.Ordinal) < text.IndexOf("second reply", StringComparison.Ordinal));
        Assert.DoesNotContain("Apples", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_message_without_replies_says_how_many_were_scanned()
    {
        var messages = await MessagesAsync();

        Assert.StartsWith("No replies to message 9 found in the 3 messages", MessageListText.Replies(messages, new(9)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forward_and_a_pin_notice_are_not_replies_to_the_message_they_refer_to()
    {
        var pin = FakeDiscordHandler.MessageJson(3, ChannelId, string.Empty, type: 6, messageReference: $$"""{"message_id":"5","channel_id":"{{ChannelId}}"}""");
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", $"[{FakeDiscordHandler.ForwardJson(4, ChannelId, "again")},{pin}]");
        using var rest = discord.CreateClient();
        var messages = await rest.GetMessagesAsync(ChannelId, new() { BatchSize = 100 }).Take(2).ToListAsync(TestContext.Current.CancellationToken);

        // ForwardJson refers to message 5 in the same channel.
        Assert.StartsWith("No replies to message 5 found in the 2 messages", MessageListText.Replies(messages, new(5)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("apple", "No messages found for 'apple'.")]
    [InlineData(null, "No messages found for those filters.")]
    public void An_empty_search_says_what_was_looked_for(string? searchText, string expected)
    {
        using var page = new SearchPage(25);

        Assert.Equal(expected, MessageListText.Found(page, searchText, 0));
    }

    [Theory]
    [InlineData("null", 0, "**Found 1 messages:** \n")]
    [InlineData("2", 0, "**Found 1 messages (Discord counts 2 in all):** \n")]
    [InlineData("2", 1, "**Found 1 messages:** \n")]
    public async Task The_total_is_given_only_when_there_are_more(string total, int offset, string header)
    {
        var answer = $$"""{"total_results":{{total}},"messages":[[{"author":{"id":"7","username":"a"},"id":"5","channel_id":"6","content":"hi","timestamp":"2026-12-15T12:00:00+00:00"}]]}""";
        using var page = new SearchPage(25);
        page.Add(await PooledJson.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(answer)), TestContext.Current.CancellationToken));

        Assert.StartsWith(header, MessageListText.Found(page, "hi", offset), StringComparison.Ordinal);
    }
}
