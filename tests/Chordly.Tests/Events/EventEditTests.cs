using Chordly.Events;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Events;

/// <summary>Changing an existing event.</summary>
public class EventEditTests
{
    private static readonly string Route = $"/guilds/{GuildId}/scheduled-events/5";

    [Fact]
    public void An_edit_knows_when_it_changes_nothing()
    {
        Assert.True(new EventEdit().ChangesNothing);
        Assert.False(new EventEdit { Description = string.Empty }.ChangesNothing);
        Assert.False(new EventEdit { Status = GuildScheduledEventStatus.Active }.ChangesNothing);
        Assert.Null(EventEdit.ReadStatus(null));
        Assert.Equal(GuildScheduledEventStatus.Canceled, EventEdit.ReadStatus("Canceled"));
        Assert.Throws<McpException>(() => EventEdit.ReadStatus("over"));
    }

    [Fact]
    public void Only_what_was_given_becomes_a_field()
    {
        var at = new DateTimeOffset(2027, 1, 15, 18, 0, 0, TimeSpan.Zero);
        var edit = new EventEdit { Name = " New ", Channel = new(7), Start = at, End = at.AddHours(1), Location = " Hall ", Status = GuildScheduledEventStatus.Active };

        Assert.Equal(
            """{"name":"New","scheduled_start_time":"2027-01-15T18:00:00Z","scheduled_end_time":"2027-01-15T19:00:00Z","channel_id":"7","entity_metadata":{"location":"Hall"},"status":2}""",
            edit.ToFields().ToJsonString());
        Assert.Equal("{}", new EventEdit().ToFields().ToJsonString());
    }

    [Fact]
    public async Task A_new_channel_is_checked_before_the_event_is_changed()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/7", FakeDiscordHandler.ChannelJson(7, 0, GuildId, "general"));

        await Assert.ThrowsAsync<McpException>(() => new EventEdit { Channel = new(7) }.SendAsync(discord.CreateClient(), new(GuildId), new(5), null, TestContext.Current.CancellationToken));

        Assert.Equal(HttpMethod.Get, Assert.Single(discord.Requests).Method);
    }

    [Fact]
    public async Task An_edit_without_a_rule_sends_what_was_given()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, Route, FakeDiscordHandler.EventJson(5, "Picnic"));
        var at = new DateTimeOffset(2027, 1, 15, 18, 0, 0, TimeSpan.Zero);
        var edit = new EventEdit { Name = " New ", Description = "about", Start = at, End = at.AddHours(1), Location = " Hall " };

        await edit.SendAsync(discord.CreateClient(), new(GuildId), new(5), null, TestContext.Current.CancellationToken);

        var body = System.Text.Json.JsonElement.Parse(Assert.Single(discord.Requests).Body!);
        Assert.Equal("New", body.GetProperty("name").GetString());
        Assert.Equal("about", body.GetProperty("description").GetString());
        Assert.Equal(at, body.GetProperty("scheduled_start_time").GetDateTimeOffset());
        Assert.Equal(at.AddHours(1), body.GetProperty("scheduled_end_time").GetDateTimeOffset());
        Assert.Equal("Hall", body.GetProperty("entity_metadata").GetProperty("location").GetString());
    }

    [Fact]
    public async Task A_new_rule_starts_at_the_events_own_time()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, Route, FakeDiscordHandler.EventJson(5, "Picnic"))
            .On(HttpMethod.Patch, Route, FakeDiscordHandler.EventJson(5, "Picnic"));
        var edit = new EventEdit();

        await edit.SendRepeatingAsync(discord.CreateClient(), new(GuildId), new(5), "daily", edit.ToFields(), null, TestContext.Current.CancellationToken);

        Assert.Contains("\"start\":\"2027-01-15T18:00:00Z\"", discord.Requests[^1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stopping_the_repeat_sends_a_null_rule_without_reading_the_event()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, Route, FakeDiscordHandler.EventJson(5, "Picnic"));
        var edit = new EventEdit();

        await edit.SendRepeatingAsync(discord.CreateClient(), new(GuildId), new(5), "none", edit.ToFields(), null, TestContext.Current.CancellationToken);

        Assert.Equal("""{"recurrence_rule":null}""", Assert.Single(discord.Requests).Body);
    }
}
