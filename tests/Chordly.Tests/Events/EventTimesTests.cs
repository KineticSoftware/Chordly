using System.Text.Json.Nodes;
using Chordly.Events;
using ModelContextProtocol;

namespace Chordly.Tests.Events;

/// <summary>Event times in request bodies.</summary>
public class EventTimesTests
{
    [Fact]
    public void A_time_is_written_in_UTC_to_the_second()
        => Assert.Equal("2027-01-15T17:00:00Z", EventTimes.Write(new DateTimeOffset(2027, 1, 15, 18, 0, 0, 500, TimeSpan.FromHours(1))));

    [Fact]
    public void A_time_argument_is_left_out_when_missing_and_null_when_empty()
    {
        var body = new JsonObject();

        EventTimes.Add(body, "a", null, "a");
        EventTimes.Add(body, "b", "  ", "b");
        EventTimes.Add(body, "c", "2027-01-15T18:00:00Z", "c");

        Assert.Equal("""{"b":null,"c":"2027-01-15T18:00:00Z"}""", body.ToJsonString());
        Assert.Throws<McpException>(() => EventTimes.Add(body, "d", "soon", "d"));
    }
}
