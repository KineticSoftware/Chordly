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
    public void The_ID_of_a_changed_occurrence_is_read_from_the_answer_that_made_it()
    {
        var answer = EventText.Occurrence(created: true, JsonNode.Parse("""{"event_exception_id":"100000000000000002","event_id":"100000000000000001","is_canceled":true}"""));

        Assert.Equal("100000000000000002", LiveSmokeTests.ExceptionId().Match(answer).Groups[1].Value);
    }
}
