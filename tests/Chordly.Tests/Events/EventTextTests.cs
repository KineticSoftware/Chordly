using System.Text.Json.Nodes;
using Chordly.Events;
using Chordly.Tests.Support;
using NetCord.Rest;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Events;

/// <summary>How events and the people interested in them are written.</summary>
public class EventTextTests
{
    private static async Task<GuildScheduledEvent> EventAsync(string? rule, string? location = "Park")
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/5", FakeDiscordHandler.EventJson(5, "Picnic", location: location, recurrenceRule: rule));
        return await discord.CreateClient().GetGuildScheduledEventAsync(GuildId, 5, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static string Rule(int frequency, int interval, string weekdays = "null", string nth = "null", string months = "null", string days = "null")
        => $$"""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":{{frequency}},"interval":{{interval}},"by_weekday":{{weekdays}},"by_n_weekday":{{nth}},"by_month":{{months}},"by_month_day":{{days}},"by_year_day":null,"count":null}""";

    [Theory]
    [InlineData(3, 1, "null", "null", "null", "null", "daily")]
    [InlineData(3, 2, "null", "null", "null", "null", "every 2 days")]
    [InlineData(2, 2, "null", "null", "null", "null", "every other week")]
    [InlineData(2, 3, "null", "null", "null", "null", "every 3 weeks")]
    [InlineData(1, 4, "null", "null", "null", "null", "every 4 months")]
    [InlineData(0, 2, "null", "null", "null", "null", "every 2 years")]
    [InlineData(3, 1, "[0,1,2,3,4]", "null", "null", "null", "daily on weekdays")]
    [InlineData(3, 1, "[0,1,2,3,5]", "null", "null", "null", "daily on Monday, Tuesday, Wednesday, Thursday, Saturday")]
    [InlineData(2, 1, "[4,6]", "null", "null", "null", "weekly on Friday, Sunday")]
    [InlineData(1, 1, "null", """[{"n":1,"day":0},{"n":5,"day":4}]""", "null", "null", "monthly on the first Monday, last Friday")]
    [InlineData(0, 1, "null", "null", "[3,12]", "[9,31]", "yearly in March, December on day 9, 31")]
    public async Task A_repeating_event_says_how_it_repeats(int frequency, int interval, string weekdays, string nth, string months, string days, string expected)
    {
        var scheduled = await EventAsync(Rule(frequency, interval, weekdays, nth, months, days));

        Assert.Contains($" | Repeats: {expected} | Interested: 4", EventText.One(scheduled), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_event_is_one_line_and_an_empty_list_is_said_plainly()
    {
        var scheduled = await EventAsync(null);

        Assert.Equal("Picnic (ID: 5) | External | Scheduled | Starts: 2027-01-15 18:00:00Z | Location: Park | Interested: 4", EventText.One(scheduled));
        Assert.Equal("Retrieved 1 scheduled events:\n- " + EventText.One(scheduled), EventText.List([scheduled]));
        Assert.Equal("No scheduled events found on this server.", EventText.List([]));
        Assert.Equal("No users are interested in this event.", EventText.Interested([]));
        Assert.Equal("No users are interested in this occurrence.", EventText.InterestedInOccurrence([]));
    }

    [Fact]
    public async Task The_answers_after_saving_name_the_event()
    {
        var scheduled = await EventAsync(null);
        var answer = JsonNode.Parse("""{"name":"Picnic","id":"5","status":2,"scheduled_start_time":"soon"}""");

        Assert.Equal("Created scheduled event: Picnic (ID: 5) starting 2027-01-15 18:00:00Z", EventText.Created(scheduled));
        Assert.Equal("Created scheduled event: Picnic (ID: 5) starting soon, repeating every other week", EventText.CreatedRepeating(answer, "every_other_week"));
        Assert.Equal("Updated scheduled event: Picnic (ID: 5), status Scheduled", EventText.Updated(scheduled));
        Assert.Equal("Updated scheduled event: Picnic (ID: 5), status Active, repeating stopped", EventText.UpdatedRepeating(answer, "none"));
        Assert.Equal("Updated scheduled event:  (ID: ), status unknown, repeating daily", EventText.UpdatedRepeating(null, "daily"));
    }

    [Fact]
    public void Occurrence_answers_fill_in_what_is_missing()
    {
        var answer = JsonNode.Parse("""{"event_exception_id":"7","event_id":"5","scheduled_start_time":"later","is_canceled":false}""");
        var users = JsonNode.Parse("""[{"user_id":"1","user":{"username":"dana"}},{"user_id":"2"}]""")!.AsArray();
        var counts = JsonNode.Parse("""{"guild_scheduled_event_count":7,"guild_scheduled_event_exception_counts":{"8":3}}""");

        Assert.Equal("Created changed occurrence 7 of event 5: starts later, ends as scheduled, canceled: false", EventText.Occurrence(true, answer));
        Assert.Equal("Retrieved 2 users interested in this occurrence:\n- dana (ID: 1)\n-  (ID: 2)", EventText.InterestedInOccurrence(users));
        Assert.Equal(
            "\n  • Interested in the whole event: 7\n  • Interested in changed occurrence 8: 3\n  • Interested in changed occurrence 9: 0",
            EventText.Counts(counts, [8, 9]));
    }
}
