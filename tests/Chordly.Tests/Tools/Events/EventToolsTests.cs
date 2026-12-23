using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using Chordly.Tools.Events;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Events;

/// <summary>The scheduled event tools.</summary>
public class EventToolsTests
{
    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong EventId = 700000000000000001;

    private const ulong VoiceId = 555000000000000002;

    private const ulong UserId = 222222222222222222;

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    private static string Voice(string name = "Lounge", int type = 2) => FakeDiscordHandler.ChannelJson(VoiceId, type, GuildId, name);

    [Fact]
    public async Task Create_external_event_needs_a_location_and_an_end_time()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event", ("name", "Picnic"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("entityType", "external"));

        Assert.True(isError);
        Assert.Contains("location and scheduledEndTime", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Create_external_event_sends_location_metadata_and_times()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(EventId, "Picnic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server,
            "save_event",
            ("name", "Picnic"),
            ("scheduledStartTime", "2027-01-15T18:00:00Z"),
            ("scheduledEndTime", "2027-01-15T19:00:00Z"),
            ("entityType", "external"),
            ("location", "Park"));

        Assert.False(isError, text);
        Assert.Contains($"Created scheduled event: Picnic (ID: {EventId})", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal(3, body.GetProperty("entity_type").GetInt32());
        Assert.Equal(2, body.GetProperty("privacy_level").GetInt32());
        Assert.Equal("Park", body.GetProperty("entity_metadata").GetProperty("location").GetString());
    }

    [Fact]
    public async Task Create_voice_event_needs_a_voice_channel()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event", ("name", "Quiz"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("entityType", "voice"), ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("not a voice or stage channel", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_event_needs_a_start_time_and_a_type_and_an_end_after_the_start()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var noStart = await CallAsync(server, "save_event", ("name", "x"), ("entityType", "voice"));
        var noType = await CallAsync(server, "save_event", ("name", "x"), ("scheduledStartTime", "2027-01-15T18:00:00Z"));
        var backwards = await CallAsync(server, "save_event", ("name", "x"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("scheduledEndTime", "2027-01-15T17:00:00Z"), ("entityType", "voice"));

        Assert.Contains("scheduledStartTime is required when creating an event", noStart.Text, StringComparison.Ordinal);
        Assert.Contains("entityType is required when creating an event", noType.Text, StringComparison.Ordinal);
        Assert.Contains("scheduledEndTime must be after scheduledStartTime", backwards.Text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("scheduledStartTime", "tomorrow", "ISO 8601")]
    [InlineData("entityType", "party", "entityType must be one of")]
    public async Task Create_event_rejects_bad_input(string key, object value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        List<(string, object?)> args = [("name", "x"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("entityType", "voice")];
        args.RemoveAll(a => a.Item1 == key);
        args.Add((key, value));

        var (isError, text) = await CallAsync(server, "save_event", [.. args]);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_event_can_start_it()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic", status: 2));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("status", "active"));

        Assert.False(isError, text);
        Assert.Contains("status Active", text, StringComparison.Ordinal);
        Assert.Equal(2, Body(discord, "PATCH").GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Edit_event_rejects_an_unknown_status()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("status", "paused"));

        Assert.True(isError);
        Assert.Contains("status must be one of", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_event_can_be_shown_by_id_and_users_needs_an_event()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var one = await CallAsync(server, "get_events", ("eventId", EventId.ToString()));
        var noEvent = await CallAsync(server, "get_events", ("users", true));

        Assert.False(one.IsError, one.Text);
        Assert.StartsWith($"Picnic (ID: {EventId})", one.Text, StringComparison.Ordinal);
        Assert.True(noEvent.IsError);
        Assert.Contains("users needs an eventId", noEvent.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Editing_an_event_cannot_change_its_type_and_creating_one_cannot_set_a_status()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var retype = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("entityType", "voice"));
        var withStatus = await CallAsync(server, "save_event", ("name", "x"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("entityType", "voice"), ("status", "active"));
        var nothing = await CallAsync(server, "save_event", ("eventId", EventId.ToString()));

        Assert.Contains("cannot be changed", retype.Text, StringComparison.Ordinal);
        Assert.Contains("only be set when editing", withStatus.Text, StringComparison.Ordinal);
        Assert.Contains("Nothing to change", nothing.Text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Editing_an_event_can_move_it_to_another_voice_channel_and_set_its_end()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{VoiceId}", Voice())
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic", entityType: 2, channelId: VoiceId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("channelId", VoiceId.ToString()), ("scheduledEndTime", "2027-01-15T19:00:00Z"));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal(VoiceId.ToString(), body.GetProperty("channel_id").ToString());
        Assert.True(body.TryGetProperty("scheduled_end_time", out _));
    }

    [Fact]
    public async Task Delete_event_names_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic"))
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/scheduled-events/{EventId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_event", ("eventId", EventId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Deleted scheduled event: Picnic", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_events_shows_type_status_start_and_interest()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events", $"[{FakeDiscordHandler.EventJson(EventId, "Picnic")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_events");

        Assert.False(isError, text);
        Assert.Contains($"- Picnic (ID: {EventId}) | External | Scheduled | Starts: 2027-01-15 18:00:00Z | Location: Park | Interested: 4", text, StringComparison.Ordinal);
        Assert.Contains("with_user_count=true", discord.Requests.Last().PathAndQuery, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_events_says_so_when_there_are_none()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_events");

        Assert.Equal("No scheduled events found on this server.", text);
    }

    [Fact]
    public async Task Event_users_are_listed()
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Get,
            $"/guilds/{GuildId}/scheduled-events/{EventId}/users",
            $$$"""[{"guild_scheduled_event_id":"{{{EventId}}}","user":{"id":"{{{UserId}}}","username":"dana","discriminator":"0","avatar":null}}]""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_events", ("eventId", EventId.ToString()), ("users", true), ("limit", 10));

        Assert.False(isError, text);
        Assert.Contains($"- dana (ID: {UserId})", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Event_user_limit_is_capped_at_100()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_events", ("eventId", EventId.ToString()), ("users", true), ("limit", 101));

        Assert.True(isError);
        Assert.Contains("between 1 and 100", text, StringComparison.Ordinal);
    }

    private const ulong ExceptionId = 710000000000000001;

    private static string ExceptionJson(bool canceled = false, string? start = "2027-01-22T19:00:00+00:00")
        => $$"""{"event_id":"{{EventId}}","event_exception_id":"{{ExceptionId}}","scheduled_start_time":{{(start is null ? "null" : $"\"{start}\"")}},"scheduled_end_time":null,"is_canceled":{{(canceled ? "true" : "false")}}}""";

    [Fact]
    public async Task Save_event_exception_creates_a_change_for_one_occurrence()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events/{EventId}/exceptions", ExceptionJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event_exception",
            ("eventId", EventId.ToString()), ("originalStartTime", "2027-01-22T18:00:00+00:00"), ("scheduledStartTime", "2027-01-22T20:00:00+01:00"));

        Assert.False(isError, text);
        Assert.Contains($"Created changed occurrence {ExceptionId} of event {EventId}", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal("2027-01-22T18:00:00Z", body.GetProperty("original_scheduled_start_time").GetString());
        Assert.Equal("2027-01-22T19:00:00Z", body.GetProperty("scheduled_start_time").GetString());
        Assert.False(body.TryGetProperty("is_canceled", out _));
    }

    [Fact]
    public async Task Save_event_exception_edits_cancels_and_restores_times()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/scheduled-events/{EventId}/exceptions/{ExceptionId}", ExceptionJson(canceled: true, start: null));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event_exception",
            ("eventId", EventId.ToString()), ("exceptionId", ExceptionId.ToString()), ("canceled", true), ("scheduledStartTime", ""));

        Assert.False(isError, text);
        Assert.StartsWith("Updated changed occurrence", text, StringComparison.Ordinal);
        Assert.Contains("canceled: true", text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.True(body.GetProperty("is_canceled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("scheduled_start_time").ValueKind);
        Assert.False(body.TryGetProperty("original_scheduled_start_time", out _));
    }

    [Theory]
    [InlineData("create", "originalStartTime is required")]
    [InlineData("badTime", "must be an ISO 8601 timestamp")]
    [InlineData("emptyEdit", "Nothing to change")]
    [InlineData("editOriginal", "only goes with creating")]
    public async Task Save_event_exception_refuses_bad_arguments_before_calling_discord(string problem, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        (string, object?)[] args = problem switch
        {
            "create" => [("eventId", EventId.ToString()), ("canceled", true)],
            "badTime" => [("eventId", EventId.ToString()), ("originalStartTime", "later")],
            "emptyEdit" => [("eventId", EventId.ToString()), ("exceptionId", ExceptionId.ToString())],
            _ => [("eventId", EventId.ToString()), ("exceptionId", ExceptionId.ToString()), ("originalStartTime", "2027-01-22T18:00:00Z"), ("canceled", true)],
        };

        var (isError, text) = await CallAsync(server, "save_event_exception", args);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Delete_event_exception_removes_the_change()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Delete, $"/guilds/{GuildId}/scheduled-events/{EventId}/exceptions/{ExceptionId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_event_exception", ("eventId", EventId.ToString()), ("exceptionId", ExceptionId.ToString()));

        Assert.False(isError, text);
        Assert.Equal($"Removed the change to occurrence {ExceptionId} of event {EventId}.", text);
    }

    [Fact]
    public async Task Get_events_counts_interested_users_per_changed_occurrence()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}", $$$"""
                {"id":"{{{EventId}}}","guild_id":"{{{GuildId}}}","name":"Game night","scheduled_start_time":"2027-01-15T18:00:00+00:00","privacy_level":2,"status":1,"entity_type":3,
                 "entity_metadata":{"location":"Here"},"user_count":4}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}/users/counts", $$$"""{"guild_scheduled_event_count":4,"guild_scheduled_event_exception_counts":{"{{{ExceptionId}}}":2}}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_events", ("eventId", EventId.ToString()), ("exceptionIds", $"{ExceptionId},710000000000000002"));

        Assert.False(isError, text);
        Assert.Contains("Interested in the whole event: 4", text, StringComparison.Ordinal);
        Assert.Contains($"changed occurrence {ExceptionId}: 2", text, StringComparison.Ordinal);
        Assert.Contains("changed occurrence 710000000000000002: 0", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery.EndsWith($"/users/counts?guild_scheduled_event_exception_ids={ExceptionId}&guild_scheduled_event_exception_ids=710000000000000002", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Get_events_lists_the_users_interested_in_one_changed_occurrence()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}/{ExceptionId}/users", $$$"""
            [{"guild_scheduled_event_id":"{{{EventId}}}","user_id":"{{{UserId}}}","user":{"id":"{{{UserId}}}","username":"dana"}}]
            """);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_events", ("eventId", EventId.ToString()), ("users", true), ("exceptionId", ExceptionId.ToString()), ("limit", 10));

        Assert.False(isError, text);
        Assert.Contains($"- dana (ID: {UserId})", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery.EndsWith("/users?limit=10", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("exceptionId", "exceptionId goes with eventId and users, and")]
    [InlineData("exceptionIds", "exceptionIds goes with eventId alone.")]
    public async Task Get_events_refuses_occurrence_arguments_in_the_wrong_combination(string key, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_events", (key, ExceptionId.ToString()));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }
    [Theory]
    [InlineData("daily", 3, 1, null, null)]
    [InlineData("weekdays", 3, 1, "[0,1,2,3,4]", null)]
    [InlineData("weekly", 2, 1, "[4]", null)]
    [InlineData("every_other_week", 2, 2, "[4]", null)]
    public void A_repeat_word_becomes_the_rule_Discord_expects(string word, int frequency, int interval, string? weekdays, string? ignored)
    {
        Assert.Null(ignored);

        // 2027-01-15 is a Friday.
        var rule = EventTools.RepeatRule(word, DateTimeOffset.Parse("2027-01-15T18:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal("2027-01-15T18:00:00Z", (string?)rule["start"]);
        Assert.Equal(frequency, (int?)rule["frequency"]);
        Assert.Equal(interval, (int?)rule["interval"]);
        Assert.Equal(weekdays, rule["by_weekday"]?.ToJsonString());
        Assert.Null(rule["by_n_weekday"]);
        Assert.Null(rule["by_month"]);
    }

    [Fact]
    public void Monthly_repeats_on_the_same_weekday_of_the_month_and_yearly_on_the_same_date()
    {
        var monthly = EventTools.RepeatRule("monthly", DateTimeOffset.Parse("2027-01-15T18:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(1, (int?)monthly["frequency"]);
        Assert.Equal("""[{"n":3,"day":4}]""", monthly["by_n_weekday"]?.ToJsonString());

        // The 29th to the 31st fall in the fifth week, which Discord reads as the last one.
        var late = EventTools.RepeatRule("monthly", DateTimeOffset.Parse("2027-01-31T18:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("""[{"n":5,"day":6}]""", late["by_n_weekday"]?.ToJsonString());

        var yearly = EventTools.RepeatRule("yearly", DateTimeOffset.Parse("2027-03-09T18:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0, (int?)yearly["frequency"]);
        Assert.Equal("[3]", yearly["by_month"]?.ToJsonString());
        Assert.Equal("[9]", yearly["by_month_day"]?.ToJsonString());

        // The day is read in UTC: 23:30 at UTC-5 on Friday is already Saturday there.
        var shifted = EventTools.RepeatRule("weekly", DateTimeOffset.Parse("2027-01-15T23:30:00-05:00", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("[5]", shifted["by_weekday"]?.ToJsonString());
        Assert.Equal("2027-01-16T04:30:00Z", (string?)shifted["start"]);
    }

    [Fact]
    public async Task Creating_with_repeats_sends_the_rule_in_one_request()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(EventId, "Standup", entityType: 2, channelId: VoiceId))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels/{VoiceId}", Voice())
            .On(HttpMethod.Get, $"/channels/{VoiceId}", Voice());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event",
            ("name", "Standup"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("entityType", "voice"), ("channelId", VoiceId.ToString()), ("description", "Daily sync"), ("repeats", "Every-Other-Week"));

        Assert.False(isError, text);
        Assert.Contains($"Created scheduled event: Standup (ID: {EventId})", text, StringComparison.Ordinal);
        Assert.Contains("repeating every other week", text, StringComparison.Ordinal);
        var post = discord.Requests.Single(r => r.Method == HttpMethod.Post);
        var body = JsonElement.Parse(post.Body!);
        Assert.Equal(2, body.GetProperty("entity_type").GetInt32());
        Assert.Equal(2, body.GetProperty("privacy_level").GetInt32());
        Assert.Equal(VoiceId.ToString(), body.GetProperty("channel_id").GetString());
        Assert.Equal("Daily sync", body.GetProperty("description").GetString());
        var rule = body.GetProperty("recurrence_rule");
        Assert.Equal(2, rule.GetProperty("frequency").GetInt32());
        Assert.Equal(2, rule.GetProperty("interval").GetInt32());
        Assert.False(body.TryGetProperty("scheduled_end_time", out _));
    }

    [Fact]
    public async Task Creating_an_external_event_with_repeats_keeps_the_location_and_end_time()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(EventId, "Market"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event",
            ("name", "Market"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("scheduledEndTime", "2027-01-15T19:00:00Z"), ("entityType", "external"), ("location", " Square "), ("repeats", "monthly"));

        Assert.False(isError, text);
        var body = Body(discord, "POST");
        Assert.Equal("Square", body.GetProperty("entity_metadata").GetProperty("location").GetString());
        Assert.Equal("2027-01-15T19:00:00Z", body.GetProperty("scheduled_end_time").GetString());
        Assert.Equal(3, body.GetProperty("recurrence_rule").GetProperty("by_n_weekday")[0].GetProperty("n").GetInt32());
    }

    [Fact]
    public async Task Repeats_none_on_a_new_event_creates_an_ordinary_one()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(EventId, "Picnic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event",
            ("name", "Picnic"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("scheduledEndTime", "2027-01-15T19:00:00Z"), ("entityType", "external"), ("location", "Park"), ("repeats", "none"));

        Assert.False(isError, text);
        Assert.False(Body(discord, "POST").TryGetProperty("recurrence_rule", out _));
    }

    [Fact]
    public async Task Editing_with_repeats_reads_the_start_from_the_event_when_none_is_given()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic", status: 2));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("repeats", "weekly"), ("name", " Picnic "), ("status", "active"), ("description", "new"), ("location", " Lawn "));

        Assert.False(isError, text);
        Assert.Contains($"Updated scheduled event: Picnic (ID: {EventId}), status Active, repeating weekly", text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.Equal("2027-01-15T18:00:00Z", body.GetProperty("recurrence_rule").GetProperty("start").GetString());
        Assert.Equal("Picnic", body.GetProperty("name").GetString());
        Assert.Equal(2, body.GetProperty("status").GetInt32());
        Assert.Equal("new", body.GetProperty("description").GetString());
        Assert.Equal("Lawn", body.GetProperty("entity_metadata").GetProperty("location").GetString());
    }

    [Fact]
    public async Task Editing_with_repeats_and_a_new_start_uses_it_without_reading_the_event()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic", entityType: 2, channelId: VoiceId))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels/{VoiceId}", Voice())
            .On(HttpMethod.Get, $"/channels/{VoiceId}", Voice());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event",
            ("eventId", EventId.ToString()), ("repeats", "yearly"), ("scheduledStartTime", "2027-03-09T10:00:00Z"), ("scheduledEndTime", "2027-03-09T11:00:00Z"), ("channelId", VoiceId.ToString()));

        Assert.False(isError, text);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Get && r.PathAndQuery.Contains("scheduled-events", StringComparison.Ordinal));
        var body = Body(discord, "PATCH");
        Assert.Equal("2027-03-09T10:00:00Z", body.GetProperty("scheduled_start_time").GetString());
        Assert.Equal("2027-03-09T11:00:00Z", body.GetProperty("scheduled_end_time").GetString());
        Assert.Equal(VoiceId.ToString(), body.GetProperty("channel_id").GetString());
        Assert.Equal(9, body.GetProperty("recurrence_rule").GetProperty("by_month_day")[0].GetInt32());
    }

    [Fact]
    public async Task Repeats_none_stops_an_event_repeating_and_needs_no_start()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("repeats", "none"));

        Assert.False(isError, text);
        Assert.Contains("repeating stopped", text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.Equal(JsonValueKind.Null, body.GetProperty("recurrence_rule").ValueKind);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Get);
    }

    [Fact]
    public async Task An_unknown_repeat_word_lists_the_choices()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("repeats", "hourly"));

        Assert.True(isError);
        Assert.Contains("repeats must be one of: none, daily, weekdays, weekly, every_other_week, monthly, yearly.", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_discord_refusal_of_the_rule_is_shown_with_its_reason()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.Error(50035, "Invalid Form Body"), HttpStatusCode.BadRequest);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event",
            ("name", "Picnic"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("scheduledEndTime", "2027-01-15T19:00:00Z"), ("entityType", "external"), ("location", "Park"), ("repeats", "daily"));

        Assert.True(isError);
        Assert.Contains("Invalid Form Body", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":3,"interval":1,"by_weekday":null,"by_n_weekday":null,"by_month":null,"by_month_day":null,"by_year_day":null,"count":null}""", "daily")]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":3,"interval":1,"by_weekday":[0,1,2,3,4],"by_n_weekday":null,"by_month":null,"by_month_day":null,"by_year_day":null,"count":null}""", "daily on weekdays")]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":2,"interval":2,"by_weekday":[0],"by_n_weekday":null,"by_month":null,"by_month_day":null,"by_year_day":null,"count":null}""", "every other week on Monday")]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":2,"interval":3,"by_weekday":[0,2],"by_n_weekday":null,"by_month":null,"by_month_day":null,"by_year_day":null,"count":null}""", "every 3 weeks on Monday, Wednesday")]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":1,"interval":1,"by_weekday":null,"by_n_weekday":[{"n":3,"day":4}],"by_month":null,"by_month_day":null,"by_year_day":null,"count":null}""", "monthly on the third Friday")]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":1,"interval":2,"by_weekday":null,"by_n_weekday":[{"n":5,"day":6}],"by_month":null,"by_month_day":null,"by_year_day":null,"count":null}""", "every 2 months on the last Sunday")]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":0,"interval":1,"by_weekday":null,"by_n_weekday":null,"by_month":[3],"by_month_day":[9],"by_year_day":null,"count":null}""", "yearly in March on day 9")]
    [InlineData("""{"start":"2027-01-15T18:00:00+00:00","end":null,"frequency":0,"interval":4,"by_weekday":null,"by_n_weekday":null,"by_month":null,"by_month_day":null,"by_year_day":null,"count":null}""", "every 4 years")]
    public async Task The_event_list_says_how_an_event_repeats(string rule, string expected)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events", "[" + FakeDiscordHandler.EventJson(EventId, "Standup", recurrenceRule: rule) + "]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_events");

        Assert.False(isError, text);
        Assert.Contains($" | Repeats: {expected} | ", text + " | ", StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_event_that_does_not_repeat_shows_no_repeat_text()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events", "[" + FakeDiscordHandler.EventJson(EventId, "Picnic") + "]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_events");

        Assert.DoesNotContain("Repeats", text, StringComparison.Ordinal);
    }

    private static readonly string TinyPng = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52]);

    [Fact]
    public async Task A_new_event_can_have_a_cover_image()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(EventId, "Picnic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event", ("name", "Picnic"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("scheduledEndTime", "2027-01-15T19:00:00Z"), ("entityType", "external"), ("location", "Park"), ("image", TinyPng));

        Assert.False(isError, text);
        Assert.StartsWith("data:image/png;base64,", Body(discord, "POST").GetProperty("image").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_events_cover_image_can_be_changed_removed_and_kept_when_it_repeats()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "Picnic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var set = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("image", TinyPng));
        var withImage = Body(discord, "PATCH").GetProperty("image").GetString();
        var removed = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("image", ""));
        var cleared = Body(discord, "PATCH").GetProperty("image").ValueKind;
        var repeating = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("image", TinyPng), ("repeats", "weekly"));
        var repeatBody = Body(discord, "PATCH");

        Assert.False(set.IsError, set.Text);
        Assert.StartsWith("data:image/png;base64,", withImage, StringComparison.Ordinal);
        Assert.False(removed.IsError, removed.Text);
        Assert.Equal(JsonValueKind.Null, cleared);
        Assert.False(repeating.IsError, repeating.Text);
        Assert.StartsWith("data:image/png;base64,", repeatBody.GetProperty("image").GetString(), StringComparison.Ordinal);
        Assert.True(repeatBody.TryGetProperty("recurrence_rule", out _));
    }

    [Fact]
    public async Task A_repeating_new_event_sends_its_cover_image_too()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(EventId, "Picnic"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event", ("name", "Picnic"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("scheduledEndTime", "2027-01-15T19:00:00Z"), ("entityType", "external"), ("location", "Park"), ("repeats", "weekly"), ("image", TinyPng));

        Assert.False(isError, text);
        var body = Body(discord, "POST");
        Assert.StartsWith("data:image/png;base64,", body.GetProperty("image").GetString(), StringComparison.Ordinal);
        Assert.True(body.TryGetProperty("recurrence_rule", out _));
    }

    [Fact]
    public async Task A_stage_event_can_be_held_in_a_stage_channel()
    {
        var stage = FakeDiscordHandler.ChannelJson(ChannelId, 13, GuildId, "Town hall");
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", stage)
            .On(HttpMethod.Post, $"/guilds/{GuildId}/scheduled-events", FakeDiscordHandler.EventJson(EventId, "Talk", entityType: 1, channelId: ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_event", ("name", "Talk"), ("scheduledStartTime", "2027-01-15T18:00:00Z"), ("entityType", "stage"), ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Equal(1, Body(discord, "POST").GetProperty("entity_type").GetInt32());
    }
}
