using System.Text;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>The answers that pick messages out of many.</summary>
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

    [Fact]
    public async Task Replies_are_listed_oldest_first()
    {
        var text = MessageListText.Replies(await MessagesAsync(), new(1));

        Assert.StartsWith("**Found 2 replies (scanned 3 messages):** \n", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf("first reply", StringComparison.Ordinal) < text.IndexOf("second reply", StringComparison.Ordinal));
        Assert.DoesNotContain("Apples", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Matches_ignore_case_and_say_how_many_were_scanned()
    {
        var messages = await MessagesAsync();

        Assert.StartsWith("**Found 1 matching messages (scanned 3):** \n", MessageListText.Matches(messages, "apple"), StringComparison.Ordinal);
        Assert.Equal("No messages containing 'pear' in the 3 most recent messages.", MessageListText.Matches(messages, "pear"));
        Assert.StartsWith("No replies to message 9 found in the 3 messages", MessageListText.Replies(messages, new(9)), StringComparison.Ordinal);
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
