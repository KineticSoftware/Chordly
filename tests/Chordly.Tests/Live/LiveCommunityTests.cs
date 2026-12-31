using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Chordly.Configuration;
using Chordly.Emojis;
using Chordly.Events;
using Chordly.Identity;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// The parts of the live run about events, expressions, invites and the bot's profile that need no Discord: what it works out, and
/// that what it looks for in an answer is what the tools write.
/// </summary>
public class LiveCommunityTests
{
    private const ulong EventId = 700000000000000001;

    [Theory]
    [InlineData("2026-12-30T10:00:00Z", "2027-01-06T18:00:00Z")]
    [InlineData("2027-01-04T23:59:00Z", "2027-01-06T18:00:00Z")]
    [InlineData("2027-01-05T00:00:00Z", "2027-01-13T18:00:00Z")]
    [InlineData("2027-03-26T12:00:00Z", "2027-04-07T18:00:00Z")]
    public void Events_start_on_a_Wednesday_two_days_off_or_more_and_not_at_the_end_of_a_month(string now, string start)
        => Assert.Equal(Time(start), LiveSmokeTests.EventStart(Time(now)));

    [Theory]
    [InlineData("2027-01-06T18:00:00Z")]
    [InlineData("2027-01-13T18:00:00Z")]
    [InlineData("2027-02-17T18:00:00Z")]
    [InlineData("2027-04-28T18:00:00Z")]
    public async Task Each_way_to_repeat_reads_as_the_run_expects(string startTime)
    {
        var start = Time(startTime);
        foreach (var (word, shown) in LiveSmokeTests.RepeatTexts(start))
        {
            var discord = new FakeDiscordHandler().On(
                HttpMethod.Get, $"/guilds/{GuildId}/scheduled-events/{EventId}", FakeDiscordHandler.EventJson(EventId, "x", recurrenceRule: RepeatRules.Rule(word, start).ToJsonString()));
            await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

            var (isError, text) = await CallAsync(server, "get_events", ("eventId", EventId.ToString()));

            Assert.False(isError, text);
            Assert.EndsWith($"| External | Scheduled | Starts: 2027-01-15 18:00:00Z | Location: Park | Repeats: {shown} | Interested: 4", text, StringComparison.Ordinal);
            Assert.Equal("4", LiveSmokeTests.InterestedCount().Match(text).Groups[1].Value);
        }
    }

    [Theory]
    [InlineData("[]", 0)]
    [InlineData("""[{"guild_scheduled_event_id":"1","user_id":"2","user":{"id":"2","username":"a","discriminator":"0","avatar":null}}]""", 1)]
    public async Task Who_is_interested_is_counted_from_both_lists(string users, int count)
    {
        var path = $"/guilds/{GuildId}/scheduled-events/{EventId}";
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, path + "/users", users)
            .On(HttpMethod.Get, path + "/8/users", users);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var ofEvent = await CallAsync(server, "get_events", ("eventId", EventId.ToString()), ("users", true));
        var ofOccurrence = await CallAsync(server, "get_events", ("eventId", EventId.ToString()), ("users", true), ("exceptionId", "8"));

        Assert.Equal(count, LiveSmokeTests.InterestedIn(ofEvent.Text));
        Assert.Equal(count, LiveSmokeTests.InterestedIn(ofOccurrence.Text));
        Assert.Null(LiveSmokeTests.InterestedIn("Discord API error 404"));
    }

    [Fact]
    public void The_numbers_of_an_event_and_its_occurrence_are_found()
    {
        var counts = EventText.Counts(JsonNode.Parse("""{"guild_scheduled_event_count":3,"guild_scheduled_event_exception_counts":{"8":2}}"""), [8]);

        Assert.Matches(LiveSmokeTests.WholeEventCount(), counts);
        Assert.Contains("Interested in changed occurrence 8: 2", counts, StringComparison.Ordinal);
        Assert.DoesNotMatch(LiveSmokeTests.WholeEventCount(), EventText.Counts(null, [8]));
    }

    [Fact]
    public async Task The_first_standard_sound_and_sticker_are_found_in_their_lists()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/soundboard-default-sounds", """[{"name":"quack (loud)","sound_id":"1","volume":1.0,"emoji_id":null,"emoji_name":"🦆"},{"name":"horn","sound_id":"2","volume":1.0}]""")
            .On(HttpMethod.Get, "/sticker-packs", """
                {"sticker_packs":[{"id":"5","name":"Pack (one)","sku_id":"1","description":"d","stickers":[
                {"id":"6","name":"Hey, you","tags":"wave","type":1,"format_type":3,"description":"d"},{"id":"7","name":"Bye","tags":"wave","type":1,"format_type":3,"description":"d"}]}]}
                """);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var sounds = await CallAsync(server, "get_expressions", ("kind", "sound"), ("scope", "standard"));
        var packs = await CallAsync(server, "get_expressions", ("kind", "sticker"), ("scope", "standard"));

        var sound = LiveSmokeTests.FirstSound().Match(sounds.Text);
        var sticker = LiveSmokeTests.FirstPackSticker().Match(packs.Text);
        Assert.Equal(("- quack (loud) (ID: 1) | volume ", "1"), (sound.Value, sound.Groups[1].Value));
        Assert.Equal(("Hey, you", "6"), (sticker.Groups[1].Value, sticker.Groups[2].Value));
    }

    [Fact]
    public void A_sound_reads_with_its_volume_and_emoji()
        => Assert.StartsWith(
            "- chordly_live_ogg (ID: 9) | volume 0.5 | emoji 🎵",
            ExpressionText.Sound(JsonNode.Parse("""{"name":"chordly_live_ogg","sound_id":"9","volume":0.5,"emoji_id":null,"emoji_name":"🎵"}""")), StringComparison.Ordinal);

    [Fact]
    public async Task Clearing_the_profile_sends_null_for_the_pictures_and_says_so()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot", bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "edit_bot_identity", ("nickname", ""), ("bio", ""), ("avatar", ""), ("banner", ""));

        Assert.False(isError, text);
        Assert.Null(LiveRun.Missing(
            text,
            [
                "was reset; it now shows its account name.", $"The bot's bio in server {GuildId} was cleared.", $"The bot's avatar in server {GuildId} was removed.",
                $"The bot's banner in server {GuildId} was removed.",
            ]));
        Assert.Equal("""{"banner":null,"avatar":null}""", discord.Requests[^1].Body);
    }

    [Theory]
    [InlineData("You are changing your avatar too fast. Try again later.", false, "Skipped")]
    [InlineData("Must be 128 or fewer in length.", true, "Failed")]
    public async Task New_pictures_are_left_out_only_when_discord_says_there_were_too_many_lately(string message, bool judged, string outcome)
    {
        var error = $$"""{"message":"Invalid Form Body","code":50035,"errors":{"avatar":{"_errors":[{"code":"AVATAR_RATE_LIMIT","message":"{{message}}"} ] } } }""";
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", error, HttpStatusCode.BadRequest);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        var run = LiveRun.ForSteps(server.Client, GuildId.ToString());

        var done = await run.ExpectUnlessTooFastAsync("edit_bot_identity", "a picture", ["was updated."], ("avatar", LiveFiles.Png(16)));

        Assert.Equal((judged, outcome), (done, Assert.Single(run.Steps).Outcome.ToString()));
    }

    [Fact]
    public async Task New_pictures_that_discord_takes_are_checked_like_any_other_call()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot", bot: true));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        var run = LiveRun.ForSteps(server.Client, GuildId.ToString());

        Assert.True(await run.ExpectUnlessTooFastAsync("edit_bot_identity", "right", ["was updated."], ("avatar", LiveFiles.Png(16))));
        Assert.True(await run.ExpectUnlessTooFastAsync("edit_bot_identity", "wrong", ["not in the answer"], ("avatar", LiveFiles.Png(16))));

        Assert.Equal([Outcome.Passed, Outcome.Failed], run.Steps.Select(step => step.Outcome));
    }

    [Theory]
    [InlineData(false, "Invite: abc for bob", "Passed", "")]
    [InlineData(false, "Invite: abc for bob and eve", "Failed", "The answer, which is not shown here, still holds the other person.")]
    [InlineData(false, "Invite: abc", "Failed", "The answer, which is not shown here, does not hold the person.")]
    [InlineData(false, "Invite: abc\nOnly usable by: not available (Discord API error 403: Missing Permissions (Discord error 50013). See)", "NoPermission", "Discord did not give a part of the answer: Discord API error 403: Missing Permissions (Discord error 50013)")]
    [InlineData(true, "Invite abc: Discord API error 404: Unknown Invite (Discord error 10006).", "Failed", "The call failed: Discord API error 404: Unknown Invite (Discord error 10006)")]
    [InlineData(true, "Invite abc is not right", "Failed", "The call failed: an error that is not shown here")]
    public void An_answer_that_is_kept_out_of_the_report_is_judged_without_showing_it(bool isError, string answer, string outcome, string note)
    {
        var judged = LiveRun.JudgeHidden(isError, answer, new([("the person", "bob")], ("the other person", "eve")));

        Assert.Equal((outcome, note), (judged.Outcome.ToString(), judged.Note));
        Assert.DoesNotContain("abc", judged.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invite_reads_with_the_event_it_points_to_and_its_role()
    {
        var made = JsonNode.Parse(FakeDiscordHandler.InviteJson("abc123", ChannelId, uses: 0, maxAge: 0))!;
        made["guild_scheduled_event"] = JsonNode.Parse(FakeDiscordHandler.EventJson(EventId, "Meeting"));
        made["roles"] = JsonNode.Parse("""[{"id":"5","name":"r","position":1,"color":0,"colors":{"primary_color":0,"secondary_color":null,"tertiary_color":null},"icon":null,"unicode_emoji":null}]""");
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/invites/abc123", made.ToJsonString())
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/invites", $"[{made.ToJsonString()}]");
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var one = await CallAsync(server, "get_invites", ("inviteCode", "https://discord.gg/abc123"), ("eventId", EventId.ToString()));
        var list = await CallAsync(server, "get_invites", ("channelId", ChannelId.ToString()));
        using var rest = discord.CreateClient();
        var invite = await rest.GetInviteAsync("abc123", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(LiveRun.Missing(
            one.Text, [$"Channel: general (ID: {ChannelId})", "Approximate members: ", "Approximate online: ", $"Event: Meeting (ID: {EventId}) starts 2027-01-15 18:00:00Z", "Expires: never"]));
        Assert.Null(LiveRun.Missing(list.Text, ["Retrieved 1 active invites:", "- https://discord.gg/abc123 | Channel: general | ", "| Uses: 0 | Max Uses: Unlimited | Max Age: Never"]));
        Assert.Equal(5UL, Assert.Single(invite.Roles!).Id);
    }

    [Fact]
    public async Task An_invite_of_another_server_is_refused_with_the_words_the_run_expects()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/discord-developers", FakeDiscordHandler.InviteJson("discord-developers", ChannelId, guildId: 7));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        foreach (var (tool, extra) in new[] { ("delete_invite", "reason"), ("edit_invite_targets", "addUserIds") })
        {
            var (isError, text) = await CallAsync(server, tool, ("inviteCode", "https://discord.gg/discord-developers"), (extra, "111111111111111111"));

            Assert.True(isError);
            Assert.Contains("Invite discord-developers does not belong to server", text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(discord.Requests, request => request.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task A_refused_step_names_the_error_the_run_expects()
    {
        var path = $"/guilds/{GuildId}/scheduled-events/{EventId}";
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Patch, path, FakeDiscordHandler.Error(180000, "Cannot update a finished event"), HttpStatusCode.BadRequest)
            .On(HttpMethod.Get, path, FakeDiscordHandler.Error(10070, "Unknown Guild Scheduled Event"), HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var over = await CallAsync(server, "save_event", ("eventId", EventId.ToString()), ("status", "active"));
        var gone = await CallAsync(server, "get_events", ("eventId", EventId.ToString()));

        Assert.True(over.IsError && gone.IsError);
        Assert.Null(LiveRun.Missing(over.Text, ["Discord API error 400", "Discord error 180000"]));
        Assert.Null(LiveRun.Missing(gone.Text, ["Discord error 10070"]));
    }

    private static DateTimeOffset Time(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
}
