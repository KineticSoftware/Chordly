using System.Text;
using System.Text.Json;
using Chordly.Benchmarks.Harness;
using Chordly.Messages;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

public class MessageReaderTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FakeDiscordHandler Channel(string page = "[]")
        => new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", page);

    private static string Page(params ulong[] ids) => "[" + string.Join(',', ids.Select(id => FakeDiscordHandler.MessageJson(id, ChannelId, $"text {id}"))) + "]";

    private static Task<string> ReadAsync(
        RestClient rest, ulong channel = ChannelId, int count = 100, string? before = null, string? after = null, string? around = null, CancellationToken? token = null)
        => MessageReader.ReadAsync(rest, new(channel), count, before, after, around, "ReadMessages", token ?? Token);

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public async Task The_answer_is_the_one_the_messages_give_as_objects(int count)
    {
        // The made-up server's messages have replies, files, line breaks, emoji and escaped characters.
        using var rest = CannedDiscord.CreateClient();
        var messages = await rest.GetMessagesAsync(Fixtures.ChannelId, new PaginationProperties<ulong> { BatchSize = count }).Take(count).ToListAsync(Token);
        var expected = new StringBuilder($"**Retrieved {count} messages:** \n");
        MessageFormatter.AppendAll(expected, messages);

        var text = await ReadAsync(rest, Fixtures.ChannelId, count);

        Assert.Equal(expected.ToString(), text);
        if (count == 100)
        {
            Assert.Contains("[Reply to: ", text, StringComparison.Ordinal);
            Assert.Contains("Attachments:", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("before")]
    [InlineData("after")]
    [InlineData("around")]
    public async Task The_request_is_the_one_NetCord_sends(string? direction)
    {
        const ulong From = 900000000000000001;
        var discord = Channel(Page(5, 4));
        using var rest = discord.CreateClient();
        if (direction == "around")
        {
            await rest.GetMessagesAroundAsync(ChannelId, From, 2, cancellationToken: Token);
        }
        else
        {
            await rest.GetMessagesAsync(ChannelId, new PaginationProperties<ulong>
            {
                From = direction is null ? null : From,
                Direction = direction == "after" ? PaginationDirection.After : PaginationDirection.Before,
                BatchSize = 2,
            }).Take(2).ToListAsync(Token);
        }

        string? Id(string name) => name == direction ? From.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        await ReadAsync(rest, count: 2, before: Id("before"), after: Id("after"), around: Id("around"));

        // One each: a full page is not a reason to ask for another.
        Assert.Equal(2, discord.Requests.Count);
        Assert.Equal(discord.Requests[0], discord.Requests[1]);
        Assert.Contains(direction ?? "limit=2", discord.Requests[1].PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_one_of_before_after_and_around_is_taken()
    {
        var discord = Channel();

        await Assert.ThrowsAsync<McpException>(() => ReadAsync(discord.CreateClient(), before: "1", after: "2"));
        await Assert.ThrowsAsync<McpException>(() => ReadAsync(discord.CreateClient(), after: "2", around: "3"));
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task An_answer_with_no_body_is_an_error_and_not_an_empty_channel()
    {
        await Assert.ThrowsAsync<JsonException>(() => ReadAsync(Channel(string.Empty).CreateClient()));
        Assert.Equal("**Retrieved 0 messages:** \n", await ReadAsync(Channel().CreateClient()));
    }

    [Fact]
    public async Task Cancelling_stops_the_request_that_is_under_way()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var discord = Channel(Page(5, 4));
        discord.Override = _ =>
        {
            cancel.Cancel();
            return null;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadAsync(discord.CreateClient(), token: cancel.Token));
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_read_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var discord = Channel();
        discord.Override = _ => FakeDiscordHandler.LimitUsedUp();
        using var rest = discord.CreateClient();
        await rest.GetMessagesAsync(ChannelId).ToListAsync(cancel.Token);

        var read = ReadAsync(rest, token: cancel.Token);

        // The fake answers at once, so a read that is not held back has already sent its request, and the limit lasts an hour.
        Assert.False(read.IsCompleted);
        Assert.Single(discord.Requests);
        await cancel.CancelAsync();

        // Bounded, so a request that does not listen to the token fails here instead of waiting out the hour.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(10), Token));
    }
}
