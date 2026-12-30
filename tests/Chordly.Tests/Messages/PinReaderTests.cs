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
