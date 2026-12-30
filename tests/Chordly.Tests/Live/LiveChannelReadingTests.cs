using System.Net;
using Chordly.Tests.Support;
using static Chordly.Tests.Live.LiveSmokeTests.ChannelSteps;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// The texts the channel steps of the live run look for, held against the tools that write them, so that a changed wording is
/// noticed here and not in the next live run.
/// </summary>
public class LiveChannelReadingTests
{
    private const string Bot = "111111111111111111", Role = "555555555555555555";

    [Fact]
    public async Task One_listed_channel_reads_as_the_run_expects()
        => await ReadsAsync(
            new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{Channel(5, "news")}]"),
            "list_channels", [Only("NEWS", "news", ChannelId.ToString())]);

    [Fact]
    public async Task Overwrites_read_as_the_run_expects()
    {
        var overwrites = $$"""[{"id":"{{Role}}","type":0,"allow":"1024","deny":"2048"},{"id":"{{Bot}}","type":1,"allow":"0","deny":"64"}]""";
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(ulong.Parse(Role), "readers")}]")
            .On(HttpMethod.Get, $"/channels/{ChannelId}", Channel(0, "general").Replace("\"permission_overwrites\":[]", "\"permission_overwrites\":" + overwrites, StringComparison.Ordinal));

        await ReadsAsync(
            discord, "get_channel",
            [Overwrite("Role readers", Role, "View Channels (1024)", "Send Messages (2048)"), Overwrite("Member", Bot, "none", "Add Reactions (64)")],
            ("channelId", ChannelId.ToString()));
    }

    [Fact]
    public async Task The_members_of_a_thread_read_as_the_run_expects()
    {
        const string member = $$"""{"id":"333333333333333333","user_id":"{{Bot}}","join_timestamp":"2026-12-14T12:00:00.000000+00:00","flags":0}""";
        var channel = ("channelId", (object?)ChannelId.ToString());

        await ReadsAsync(Thread($"[{member}]"), "get_channel", [InThread(Bot)], channel);
        await ReadsAsync(Thread("[]"), "get_channel", [InThread()], channel);

        static FakeDiscordHandler Thread(string members) => new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ThreadJson(ChannelId, 5, "talk"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/thread-members", members);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    public async Task A_voice_state_reads_as_the_run_expects(bool muted, bool deafened, bool suppressed)
    {
        var state = $$"""
            {"guild_id":"{{GuildId}}","channel_id":"{{ChannelId}}","user_id":"{{Bot}}","session_id":"s","mute":{{Json(muted)}},"deaf":{{Json(deafened)}},"self_mute":true,"self_deaf":false,
             "self_video":false,"suppress":{{Json(suppressed)}},"request_to_speak_timestamp":null}
            """;
        string[] expected = muted ? [InVoice(ChannelId.ToString(), muted, deafened)] : [InVoice(ChannelId.ToString(), muted, deafened), OnStage(ChannelId.ToString(), suppressed)];

        await ReadsAsync(Voice(state, HttpStatusCode.OK), "get_members", expected, ("userId", Bot), ("includeVoiceState", true));

        static string Json(bool value) => value ? "true" : "false";
    }

    [Fact]
    public async Task A_member_who_is_not_in_voice_reads_as_the_run_expects()
        => await ReadsAsync(
            Voice(FakeDiscordHandler.Error(10065, "Unknown Voice State"), HttpStatusCode.NotFound), "get_members", [NotInVoice], ("userId", Bot), ("includeVoiceState", true));

    [Fact]
    public async Task A_reason_in_the_audit_log_reads_as_the_run_expects()
    {
        var log = $$"""
            {"audit_log_entries":[{"id":"1","action_type":192,"user_id":"{{Bot}}","target_id":"{{ChannelId}}","reason":"{{Reason}}"}],"users":[],"webhooks":[],"integrations":[],"threads":[],
             "guild_scheduled_events":[],"auto_moderation_rules":[],"application_commands":[]}
            """;

        await ReadsAsync(new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", log), "get_audit_log", [Logged], ("actionType", "192"), ("limit", 1));
    }

    [Fact]
    public async Task A_tags_ID_is_found_in_what_get_channel_writes()
    {
        await using var server = await TestMcpServer.StartAsync(
            new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ForumJson(ChannelId, "bugs")), GuildId.ToString());

        var (_, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.Equal(FakeDiscordHandler.BugTag.ToString(), TagId("Bug").Match(text).Groups[1].Value);
        Assert.DoesNotMatch(TagId("Bu"), text);
    }

    [Theory]
    [InlineData("3072", 3072UL)]
    [InlineData("0", 0UL)]
    public async Task A_permission_number_is_read_from_what_get_permissions_writes(string permissions, ulong bits)
    {
        await using var server = await TestMcpServer.StartAsync(
            new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/permissions/member/{Bot}", $$"""{"permissions":"{{permissions}}"}"""), GuildId.ToString());

        var (_, text) = await CallAsync(server, "get_permissions", ("memberId", Bot));

        Assert.Equal(bits, Bits(text));
    }

    [Fact]
    public void An_answer_without_a_permission_number_has_no_bits()
        => Assert.Null(Bits("Discord API error 403: Missing Permissions (Discord error 50013)."));

    [Theory]
    [InlineData(true, "a", "b", "c")]
    [InlineData(true, "a", "c")]
    [InlineData(false, "b", "a")]
    [InlineData(false, "a", "a")]
    [InlineData(false, "d")]
    public void Order_is_told_from_presence(bool ordered, params string[] parts)
        => Assert.Equal(ordered, InOrder("a b c", parts));

    private static string Channel(int type, string name) => FakeDiscordHandler.ChannelJson(ChannelId, type, GuildId, name);

    private static FakeDiscordHandler Voice(string state, HttpStatusCode status) => new FakeDiscordHandler()
        .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{Bot}", FakeDiscordHandler.MemberJson(ulong.Parse(Bot), "test-bot", bot: true))
        .On(HttpMethod.Get, $"/guilds/{GuildId}/voice-states/{Bot}", state, status);

    private static async Task ReadsAsync(FakeDiscordHandler discord, string tool, string[] expected, params (string, object?)[] arguments)
    {
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, tool, arguments);

        Assert.False(isError, text);
        Assert.True(LiveRun.Missing(text, expected) is null, text);
    }
}
