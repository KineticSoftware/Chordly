using System.Globalization;
using System.Net;
using System.Web;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;

namespace Chordly.Tests.Messages;

public class PinReaderTests
{
    private const ulong Channel = 200000000000000001;

    [Theory]
    [InlineData(0, 100, 0, 1)]
    [InlineData(49, 100, 49, 1)]
    [InlineData(50, 100, 50, 2)] // a full page may not be the last
    [InlineData(51, 100, 51, 2)]
    [InlineData(120, 100, 100, 3)] // 50, then 50 with some of the first page again, then the rest
    [InlineData(120, 2, 2, 1)]
    [InlineData(120, 50, 50, 1)]
    public async Task Every_pin_is_read_once_though_several_are_from_one_second(int there, int count, int expected, int requests)
    {
        // Three pins a second, the latest first; so a page of 50 ends within a second.
        var pinned = Enumerable.Range(0, there).Select(i => (Id: 1000 - i, At: new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero).AddMilliseconds(-333 * i))).ToList();
        var discord = new FakeDiscordHandler { Override = request => Page(request, pinned) };
        using var rest = discord.CreateClient();

        var pins = await PinReader.ReadAsync(rest, new Snowflake<ChannelKind>(Channel), count, TestContext.Current.CancellationToken);

        Assert.Equal(pinned.Take(expected).Select(pin => (ulong)pin.Id), pins.Select(pin => pin.Message.Id));
        Assert.Equal(requests, discord.Requests.Count);
    }

    [Fact]
    public async Task More_than_a_page_from_one_second_does_not_end_the_reading()
    {
        // 60 pins from one second, then 5 from the second before it.
        var newest = new DateTimeOffset(2026, 12, 30, 12, 0, 0, 900, TimeSpan.Zero);
        var pinned = Enumerable.Range(0, 65).Select(i => (Id: 1000 - i, At: i < 60 ? newest.AddMilliseconds(-10 * i) : newest.AddSeconds(-1).AddMilliseconds(-i))).ToList();
        var discord = new FakeDiscordHandler { Override = request => Page(request, pinned) };
        using var rest = discord.CreateClient();

        var pins = await PinReader.ReadAsync(rest, new Snowflake<ChannelKind>(Channel), 100, TestContext.Current.CancellationToken);

        Assert.Equal(pinned.Take(50).Concat(pinned.Skip(60)).Select(pin => (ulong)pin.Id), pins.Select(pin => pin.Message.Id));
        Assert.Equal(3, discord.Requests.Count);
    }

    [Fact]
    public async Task A_cancelled_reading_stops_waiting_for_the_rate_limit()
    {
        var pinned = Enumerable.Range(0, 120).Select(i => (Id: 1000 - i, At: new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero).AddSeconds(-i))).ToList();
        var discord = new FakeDiscordHandler
        {
            Override = request =>
            {
                // The last request Discord allows for an hour, so the second page has to wait.
                var response = FakeDiscordHandler.LimitUsedUp();
                response.Content = Page(request, pinned).Content;
                return response;
            },
        };
        using var rest = discord.CreateClient();
        using var stop = new CancellationTokenSource();

        var read = PinReader.ReadAsync(rest, new Snowflake<ChannelKind>(Channel), 100, stop.Token);
        Assert.False(read.IsCompleted);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Single(discord.Requests);
    }

    /// <summary>Answers as Discord does: up to 50 pins that are older than <c>before</c>.</summary>
    private static HttpResponseMessage Page(FakeDiscordHandler.Recorded request, List<(int Id, DateTimeOffset At)> pinned)
    {
        var before = HttpUtility.ParseQueryString(new Uri("https://discord.com" + request.PathAndQuery).Query)["before"];
        var limit = before is null ? DateTimeOffset.MaxValue : DateTimeOffset.Parse(before, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var older = pinned.Where(pin => pin.At < limit).ToList();
        var items = older.Take(50).Select(pin => $$"""{"pinned_at":"{{pin.At:o}}","message":{{FakeDiscordHandler.MessageJson((ulong)pin.Id, Channel, "m")}} }""");
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"items":[{{string.Join(',', items)}}],"has_more":{{(older.Count > 50 ? "true" : "false")}} }""", null, "application/json"),
        };
    }
}
