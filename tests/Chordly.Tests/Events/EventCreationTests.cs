using Chordly.Events;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Events;

/// <summary>Creating events.</summary>
public class EventCreationTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 15, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_external_event_needs_a_place_and_an_end()
    {
        var properties = EventCreation.Read(" Meet ", Start, Start.AddHours(1), "external", null, new(5), " Park ", default);

        Assert.Equal("Meet", properties.Name);
        Assert.Equal("Park", properties.Metadata!.Location);
        Assert.Null(properties.ChannelId);
        Assert.Throws<McpException>(() => EventCreation.Read("Meet", Start, null, "external", null, null, "Park", default));
        Assert.Throws<McpException>(() => EventCreation.Read("Meet", Start, Start, "external", null, null, " ", default));
    }

    [Theory]
    [InlineData(null, true, "voice", 5ul)]
    [InlineData("Meet", false, "voice", 5ul)]
    [InlineData("Meet", true, null, 5ul)]
    [InlineData("Meet", true, "party", 5ul)]
    [InlineData("Meet", true, "stage", null)]
    public void Missing_or_wrong_arguments_are_refused(string? name, bool started, string? type, ulong? channel)
        => Assert.Throws<McpException>(() => EventCreation.Read(name, started ? Start : null, null, type, null, channel is { } id ? new(id) : null, null, default));

    [Fact]
    public void The_body_of_a_repeating_event_carries_the_rule()
    {
        var properties = EventCreation.Read("Meet", Start, Start.AddHours(1), "voice", "d", new(5), null, default);

        var body = EventCreation.RepeatingBody(properties, null, "daily");

        Assert.Equal("Meet", (string?)body["name"]);
        Assert.Equal("d", (string?)body["description"]);
        Assert.Equal("5", (string?)body["channel_id"]);
        Assert.Equal("2027-01-15T19:00:00Z", (string?)body["scheduled_end_time"]);
        Assert.Equal((int)GuildScheduledEventEntityType.Voice, (int?)body["entity_type"]);
        Assert.Equal((int)GuildScheduledEventRecurrenceRuleFrequency.Daily, (int?)body["recurrence_rule"]!["frequency"]);
        Assert.False(body.ContainsKey("entity_metadata"));
        Assert.False(body.ContainsKey("image"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_channel_is_checked_before_the_event_is_created(bool repeating)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/5", FakeDiscordHandler.ChannelJson(5, 2, GuildId, "lounge"))
            .On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(9, "Meet", entityType: 2, channelId: 5));
        var properties = EventCreation.Read("Meet", Start, null, "voice", null, new(5), null, default);
        var rest = discord.CreateClient();
        var token = TestContext.Current.CancellationToken;

        var name = repeating
            ? (string?)(await EventCreation.CreateRepeatingAsync(rest, new(GuildId), properties, EventCreation.RepeatingBody(properties, null, "daily"), null, token))!["name"]
            : (await EventCreation.CreateAsync(rest, new(GuildId), properties, null, token)).Name;

        Assert.Equal("Meet", name);
        Assert.Equal([HttpMethod.Get, HttpMethod.Post], discord.Requests.Select(r => r.Method));
    }
}
