using System.Net;
using System.Text.Json.Nodes;
using Chordly.Emojis;
using Chordly.Events;
using Chordly.Server;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// How the live run reads answers. The answers here come from the code that writes them, so these run without a Discord server
/// and notice a changed wording before the next live run.
/// </summary>
public class LiveReadingTests
{
    [Fact]
    public async Task A_section_Discord_refused_is_found_inside_a_successful_answer()
    {
        var section = await ServerSections.UnderTitleAsync("Templates", () => throw new McpException("Discord said no."));

        Assert.Equal("Templates: not available. Discord said no.", LiveRun.RefusedPart("Server Name: Test\n\n" + section + "\n\nWidget:\n - Enabled: False"));
    }

    [Fact]
    public async Task A_list_an_invite_would_not_give_is_found()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId))
            .On(HttpMethod.Get, "/invites/abc123/target-users", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("withTargetUsers", true));

        Assert.False(isError, text);
        Assert.StartsWith("Only usable by: not available (", LiveRun.RefusedPart(text), StringComparison.Ordinal);
    }

    [Fact]
    public void A_sound_the_server_cannot_play_is_not_a_refusal()
    {
        var sound = ExpressionText.Sound(JsonNode.Parse("""{"name":"horn","sound_id":"100000000000000001","volume":1,"available":false}"""));

        Assert.Contains("not available", sound, StringComparison.Ordinal);
        Assert.Null(LiveRun.RefusedPart(sound));
    }

    [Fact]
    public async Task What_the_run_looks_for_in_a_read_is_what_a_read_writes()
    {
        var embeds = $$"""[{"title":"{{LiveSmokeTests.SentTitle}}","description":"{{LiveSmokeTests.SentDescription}}","type":"rich"}]""";
        var reactions = ""","reactions":[{"emoji":{"id":null,"name":"👍"},"count":1,"me":true}]""";
        var message = FakeDiscordHandler.MessageJson(70, ChannelId, LiveSmokeTests.SentText, extra: reactions, embeds: embeds);
        var discord = new FakeDiscordHandler()
        .On(HttpMethod.Get, $"/channels/{ChannelId}/messages", $"[{message}]")
        .On(HttpMethod.Get, $"/channels/{ChannelId}/messages/70", message);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "read_messages", ("channelId", ChannelId.ToString()));
        var one = await CallAsync(server, "read_messages", ("channelId", ChannelId.ToString()), ("messageId", "70"));

        Assert.False(isError, text);
        Assert.False(one.IsError, one.Text);
        Assert.Null(LiveRun.Missing(text, [LiveSmokeTests.SentText, LiveSmokeTests.SentReaction, LiveSmokeTests.SentEmbed, LiveSmokeTests.SentDescription]));
        Assert.Null(LiveRun.Missing(one.Text, [LiveSmokeTests.SentText, LiveSmokeTests.SentReaction]));
    }

    [Fact]
    public async Task What_the_run_looks_for_in_a_forward_is_what_a_read_writes()
    {
        var forwarded = $$$"""
            ,"message_reference":{"type":1,"message_id":"60","channel_id":"{{{ChannelId}}}"},
            "message_snapshots":[{"message":{"type":0,"flags":0,"content":"{{{LiveForward.Text}}}","timestamp":"2026-01-02T03:04:05.000000+00:00",
            "mentions":[],"mention_roles":[],
            "attachments":[{"id":"80","filename":"{{{LiveForward.FileName}}}","size":17,"url":"https://cdn.discordapp.com/x","proxy_url":"https://media.discordapp.net/x"}],
            "embeds":[{"title":"{{{LiveForward.Title}}}","type":"rich"}]}}]
            """;
        var message = FakeDiscordHandler.MessageJson(70, ChannelId, string.Empty, extra: forwarded);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}/messages", $"[{message}]")
            .On(HttpMethod.Get, $"/channels/{ChannelId}/messages/70", message);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var list = await CallAsync(server, "read_messages", ("channelId", ChannelId.ToString()));
        var one = await CallAsync(server, "read_messages", ("channelId", ChannelId.ToString()), ("messageId", "70"));
        var found = await CallAsync(server, "search_messages", ("channelId", ChannelId.ToString()), ("searchText", LiveForward.Text));

        Assert.False(list.IsError, list.Text);
        Assert.False(one.IsError, one.Text);
        Assert.False(found.IsError, found.Text);
        Assert.Null(LiveRun.Missing(list.Text, LiveForward.Shown));
        Assert.Null(LiveRun.Missing(one.Text, LiveForward.Shown));
        Assert.Null(LiveRun.Missing(found.Text, ["Found 1 matching", LiveForward.Text]));
    }

    [Fact]
    public void A_text_an_answer_lacks_is_named()
    {
        Assert.Equal("second", LiveRun.Missing("the first", ["first", "second"]));
        Assert.Null(LiveRun.Missing("the first", ["first"]));
    }

    [Theory]
    [InlineData(new[] { "100000000000000007" }, true)]
    [InlineData(new[] { "100000000000000008" }, false)]
    [InlineData(new[] { "100000000000000007", "100000000000000008" }, false)]
    [InlineData(new string[0], false)]
    public async Task Only_a_bot_in_the_test_server_alone_passes_for_a_test_bot(string[] servers, bool passes)
    {
        const string testServer = "100000000000000007";
        // A server's name can hold anything, such as the line that would be looked for.
        var list = string.Join(',', servers.Select(id => $$"""{"id":"{{id}}","name":"x (ID: {{testServer}})","icon":null,"owner":false,"permissions":"0","features":[]}"""));
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", """{"id":"222222222222222222","username":"test-bot","discriminator":"0","avatar":null}""")
            .On(HttpMethod.Get, "/users/@me/guilds", $"[{list}]");
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "get_bot_identity", ("include", "servers"));

        Assert.False(isError, text);
        Assert.Equal(passes, LiveSmokeTests.OnlyInServer(text, testServer));
    }

    [Theory]
    [InlineData("Bot\n\nServers (2):\n- Somewhere (ID: 100000000000000008)\n- Else (ID: 100000000000000009)", null, "Somewhere", true)]
    [InlineData("Bot\n\nServers (2):\n- Somewhere (ID: 100000000000000008)\n- Else (ID: 100000000000000009)", "true", "Somewhere", false)]
    [InlineData("Discord error: no such thing as 100000000000000008", "true", "100000000000000008", false)]
    public void A_public_log_is_not_told_which_servers_the_bot_is_in(string identity, string? githubActions, string detail, bool shown)
    {
        var text = LiveSmokeTests.ServersToShow(identity, githubActions);

        Assert.Equal(shown, text.Contains(detail, StringComparison.Ordinal));
        if (identity.Contains("Servers (2)", StringComparison.Ordinal))
        {
            Assert.Contains("Servers (2)", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("see /channels/100000000000000007/5", "100000000000000007", "see /channels/(test server)/5")]
    [InlineData("nothing to hide", "100000000000000007", "nothing to hide")]
    [InlineData("no server yet", "", "no server yet")]
    [InlineData("a | b\nc https://discord.com/api/webhooks/1/x y", "", "a / b c (webhook URL) y")]
    public void A_note_is_shown_on_one_line_without_the_test_servers_id(string note, string guildId, string shown)
        => Assert.Equal(shown, LiveRun.Shown(note, guildId));

    [Fact]
    public void An_id_that_the_cut_would_split_is_hidden_whole()
    {
        const string Id = "100000000000000007";

        var shown = LiveRun.Shown(new string('x', 210) + Id + new string('y', 40), Id);

        Assert.Equal(220, shown.Length);
        Assert.EndsWith("x(test serv", shown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Discord API error 404: Unknown Entitlement (Discord error 10029).", "Unknown Entitlement", "Expected")]
    [InlineData(true, "Discord API error 404: Unknown Entitlement (Discord error 10029).", null, "Refused")]
    [InlineData(true, "Discord API error 404: Unknown Guild (Discord error 10004).", "Unknown Entitlement", "Refused")]
    [InlineData(true, "Preview mode (CHORDLY_PREVIEW): nothing was changed.", "Unknown Entitlement", "Previewed")]
    [InlineData(false, "Consumed.", "Unknown Entitlement", "Failed")]
    public void Only_the_missing_thing_the_run_made_up_is_an_expected_refusal(bool isError, string answer, string? unknown, string outcome)
        => Assert.Equal(outcome, LiveRun.JudgePreview(isError, answer, unknown).Outcome.ToString());

    [Fact]
    public void The_bots_servers_are_asked_for_without_an_allow_list_and_read_only()
    {
        var environment = LiveRun.EnvironmentForServerList("100000000000000007", "data", tokenFile: null);

        Assert.Null(environment["CHORDLY_ALLOWED_GUILD_IDS"]);
        Assert.Null(environment["Discord__AllowedGuildIds"]);
        Assert.Equal("true", environment["CHORDLY_READONLY"]);
    }
    [Theory]
    [InlineData("test-bot.token", true)]
    [InlineData(null, false)]
    public void A_token_in_the_environment_gives_way_to_a_token_file(string? tokenFile, bool takenAway)
    {
        var environment = LiveRun.EnvironmentFor("1", "data", preview: false, tokenFile);

        Assert.Equal(takenAway, environment.TryGetValue("CHORDLY_DISCORD_TOKEN", out var token) && token is null);
    }

    [Fact]
    public void The_ID_of_a_changed_occurrence_is_read_from_the_answer_that_made_it()
    {
        var answer = EventText.Occurrence(created: true, JsonNode.Parse("""{"event_exception_id":"100000000000000002","event_id":"100000000000000001","is_canceled":true}"""));

        Assert.Equal("100000000000000002", LiveSmokeTests.ExceptionId().Match(answer).Groups[1].Value);
    }

    [Theory]
    [InlineData(true, "Discord error 50001. It needs the Server Members intent.", "Expected")]
    [InlineData(true, "Discord error 50001. Check that the bot can view it.", "Failed")]
    [InlineData(false, "Members (1): the Server Members intent, Discord error 50001", "Failed")]
    public void A_refusal_the_run_caused_has_to_be_an_error_that_says_so(bool isError, string answer, string outcome)
        => Assert.Equal(outcome, LiveRun.JudgeRefusal(isError, answer, "why", ["Discord error 50001", "Server Members intent"]).Outcome.ToString());

    [Fact]
    public void An_answer_that_should_have_been_refused_is_not_put_in_the_public_report()
        => Assert.DoesNotContain("somebody", LiveRun.JudgeRefusal(false, "Members (1): somebody", "why", []).Note, StringComparison.Ordinal);
}
