using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Invites;

/// <summary>The invite tools and the invite-code parsing they use.</summary>
public class InviteToolsTests
{
    private static readonly string DefaultGuild = GuildId.ToString();

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    private static string TextChannel() => FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general");

    [Fact]
    public async Task Get_invites_refuses_a_code_together_with_a_channel()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("not both", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Create_invite_defaults_to_one_day_and_unlimited_uses()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Post, $"/channels/{ChannelId}/invites", FakeDiscordHandler.InviteJson("abc123", ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_invite", ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Created invite: https://discord.gg/abc123", text, StringComparison.Ordinal);
        Assert.Contains("Max Age: 86400s", text, StringComparison.Ordinal);
        Assert.Contains("Max Uses: Unlimited", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal(86400, body.GetProperty("max_age").GetInt32());
        Assert.Equal(0, body.GetProperty("max_uses").GetInt32());
    }

    [Theory]
    [InlineData("maxAge", 604801, "between 0 and 604800")]
    [InlineData("maxUses", 101, "between 0 and 100")]
    public async Task Create_invite_rejects_out_of_range_values(string key, int value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_invite", ("channelId", ChannelId.ToString()), (key, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Create_invite_refuses_a_category()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 4, GuildId, "Info"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_invite", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("does not support invites", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_invites_uses_the_server_route_or_the_channel_route()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/invites", $"[{FakeDiscordHandler.InviteJson("abc123", ChannelId)}]")
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Get, $"/channels/{ChannelId}/invites", $"[{FakeDiscordHandler.InviteJson("def456", ChannelId, uses: 1, maxUses: 5, maxAge: 0)}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, all) = await CallAsync(server, "get_invites");
        var (isError, one) = await CallAsync(server, "get_invites", ("channelId", ChannelId.ToString()));

        Assert.Contains("- https://discord.gg/abc123 | Channel: general | By: alice | Uses: 2 | Max Uses: Unlimited | Max Age: 86400s", all, StringComparison.Ordinal);
        Assert.False(isError, one);
        Assert.Contains("def456", one, StringComparison.Ordinal);
        Assert.Contains("Max Uses: 5 | Max Age: Never", one, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_invites_says_so_when_there_are_none()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/invites", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_invites");

        Assert.Equal("No active invites found on this server.", text);
    }

    [Fact]
    public async Task Delete_invite_accepts_a_full_url()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId))
            .On(HttpMethod.Delete, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_invite", ("inviteCode", "https://discord.gg/abc123"));

        Assert.False(isError, text);
        Assert.Equal("Successfully deleted invite: abc123", text);
    }

    [Fact]
    public async Task Delete_invite_from_another_server_is_refused()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId, guildId: 999999999999999999));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_invite", ("inviteCode", "abc123"));

        Assert.True(isError);
        Assert.Contains("does not belong to server", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task An_invite_for_other_people_is_not_blamed_on_a_permission()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"));

        Assert.True(isError);
        Assert.Contains("for some people only", text, StringComparison.Ordinal);
        Assert.DoesNotContain("The bot lacks", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Looking_up_one_invite_asks_for_counts_by_default()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "discord.com/invite/abc123"));

        Assert.False(isError, text);
        Assert.Contains("Invite: **abc123** (https://discord.gg/abc123)", text, StringComparison.Ordinal);
        Assert.Contains("Server: Test Server", text, StringComparison.Ordinal);
        Assert.Contains("Approximate members: 10", text, StringComparison.Ordinal);
        Assert.Contains("with_counts=true", discord.Requests.Last().PathAndQuery, StringComparison.OrdinalIgnoreCase);
    }

    private const string Alice = "222222222222222222";
    private const string Bob = "333333333333333333";

    private static FakeDiscordHandler WithInvite()
        => new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId));

    [Fact]
    public async Task Create_invite_can_be_restricted_to_users_and_sends_them_as_a_file()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Post, $"/channels/{ChannelId}/invites", FakeDiscordHandler.InviteJson("abc123", ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_invite", ("channelId", ChannelId.ToString()), ("targetUserIds", $"{Alice}, {Bob},{Alice}"));

        Assert.False(isError, text);
        Assert.Contains($"Only usable by: {Alice}, {Bob}", text, StringComparison.Ordinal);
        var body = discord.Requests.Last(r => r.Method == HttpMethod.Post).Body!;
        Assert.Contains("target_users_file", body, StringComparison.Ordinal);
        Assert.Contains(Alice, body, StringComparison.Ordinal);
        Assert.Contains(Bob, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_invites_with_target_users_shows_the_list_and_the_job_status()
    {
        var discord = WithInvite()
            .On(HttpMethod.Get, "/invites/abc123/target-users", $"user_id\n{Alice}\n{Bob}\n")
            .On(HttpMethod.Get, "/invites/abc123/target-users/job-status",
                """{"status":2,"total_users":2,"processed_users":2,"created_at":"2026-12-01T10:00:00+00:00","completed_at":"2026-12-01T10:00:05+00:00","error_message":null}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("withTargetUsers", true));

        Assert.False(isError, text);
        Assert.Contains($"Only usable by: {Alice}, {Bob}", text, StringComparison.Ordinal);
        Assert.Contains("Last change to the list: Completed (2 of 2 users)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_invites_with_target_users_shows_the_list_when_no_job_was_ever_started()
    {
        var discord = WithInvite()
            .On(HttpMethod.Get, "/invites/abc123/target-users", $"user_id\n{Alice}\n")
            .On(HttpMethod.Get, "/invites/abc123/target-users/job-status", FakeDiscordHandler.Error(10124, "Unknown invite target users job"), System.Net.HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("withTargetUsers", true));

        Assert.False(isError, text);
        Assert.Contains($"Only usable by: {Alice}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Last change to the list", text, StringComparison.Ordinal);
        Assert.DoesNotContain("not available", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_invites_with_target_users_still_reports_an_invite_that_went_away_between_the_two_reads()
    {
        var discord = WithInvite()
            .On(HttpMethod.Get, "/invites/abc123/target-users", $"user_id\n{Alice}\n")
            .On(HttpMethod.Get, "/invites/abc123/target-users/job-status", FakeDiscordHandler.Error(10006, "Unknown Invite"), System.Net.HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("withTargetUsers", true));

        Assert.False(isError, text);
        Assert.Contains("Only usable by: not available (", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invite_whose_last_person_was_taken_off_is_for_everyone()
    {
        // Discord answers 404 for the list then, not an empty one.
        var discord = WithInvite()
            .On(HttpMethod.Get, "/invites/abc123/target-users", FakeDiscordHandler.Error(10129, "Unknown invite target users"), System.Net.HttpStatusCode.NotFound)
            .On(HttpMethod.Get, "/invites/abc123/target-users/job-status", FakeDiscordHandler.Error(10124, "Unknown invite target users job"), System.Net.HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("withTargetUsers", true));

        Assert.False(isError, text);
        Assert.Contains("Only usable by: everyone (no restriction)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_invites_with_target_users_says_so_when_discord_refuses_the_list()
    {
        var discord = WithInvite().On(HttpMethod.Get, "/invites/abc123/target-users", FakeDiscordHandler.Error(50013, "Missing Permissions"), System.Net.HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("withTargetUsers", true));

        Assert.False(isError, text);
        Assert.Contains("Only usable by: not available (", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_invite_targets_adds_and_removes_one_user_by_the_single_routes()
    {
        var discord = WithInvite()
            .On(HttpMethod.Put, $"/invites/abc123/target-users/{Alice}", string.Empty, System.Net.HttpStatusCode.NoContent)
            .On(HttpMethod.Delete, $"/invites/abc123/target-users/{Bob}", string.Empty, System.Net.HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_invite_targets", ("inviteCode", "https://discord.gg/abc123"), ("addUserIds", Alice), ("removeUserIds", Bob));

        Assert.False(isError, text);
        Assert.Contains("added 1 and removed 1", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.Method == HttpMethod.Put && r.PathAndQuery == $"/invites/abc123/target-users/{Alice}");
        Assert.Contains(discord.Requests, r => r.Method == HttpMethod.Delete && r.PathAndQuery == $"/invites/abc123/target-users/{Bob}");
    }

    [Fact]
    public async Task Edit_invite_targets_uses_the_bulk_routes_for_several_users()
    {
        var discord = WithInvite()
            .On(HttpMethod.Post, "/invites/abc123/target-users/bulk-add", string.Empty, System.Net.HttpStatusCode.NoContent)
            .On(HttpMethod.Post, "/invites/abc123/target-users/bulk-delete", string.Empty, System.Net.HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_invite_targets",
            ("inviteCode", "abc123"), ("addUserIds", $"{Alice},{Bob}"), ("removeUserIds", "444444444444444444,555555555555555555"));

        Assert.False(isError, text);
        var posts = discord.Requests.Where(r => r.Method == HttpMethod.Post).ToArray();
        Assert.Equal("/invites/abc123/target-users/bulk-add", posts[0].PathAndQuery);
        Assert.Equal([Alice, Bob], JsonElement.Parse(posts[0].Body!).GetProperty("user_ids").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal("/invites/abc123/target-users/bulk-delete", posts[1].PathAndQuery);
    }

    [Fact]
    public async Task Edit_invite_targets_replaces_the_whole_list_with_a_file()
    {
        var discord = WithInvite().On(HttpMethod.Put, "/invites/abc123/target-users", string.Empty, System.Net.HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_invite_targets", ("inviteCode", "abc123"), ("replaceUserIds", $"{Alice},{Bob}"));

        Assert.False(isError, text);
        Assert.Equal("Invite abc123 is now restricted to 2 users.", text);
        var put = discord.Requests.Single(r => r.Method == HttpMethod.Put);
        Assert.Contains("target_users_file", put.Body!, StringComparison.Ordinal);
        Assert.Contains(Bob, put.Body!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("none", "Give at least one of")]
    [InlineData("replaceAndAdd", "cannot be combined")]
    [InlineData("overlap", "both addUserIds and removeUserIds")]
    [InlineData("badId", "must be a Discord ID")]
    public async Task Edit_invite_targets_refuses_bad_arguments_before_calling_discord(string problem, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        (string, object?)[] args = problem switch
        {
            "none" => [("inviteCode", "abc123")],
            "replaceAndAdd" => [("inviteCode", "abc123"), ("replaceUserIds", Alice), ("addUserIds", Bob)],
            "overlap" => [("inviteCode", "abc123"), ("addUserIds", Alice), ("removeUserIds", Alice)],
            _ => [("inviteCode", "abc123"), ("addUserIds", "alice")],
        };

        var (isError, text) = await CallAsync(server, "edit_invite_targets", args);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_invite_targets_refuses_an_invite_from_another_server()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId, guildId: 999999999999999999));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_invite_targets", ("inviteCode", "abc123"), ("addUserIds", Alice));

        Assert.True(isError);
        Assert.Contains("does not belong to server", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task Create_invite_can_give_roles_and_refuses_the_everyone_role()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Post, $"/channels/{ChannelId}/invites", FakeDiscordHandler.InviteJson("abc123", ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_invite", ("channelId", ChannelId.ToString()), ("roleIds", "555000000000000001, 555000000000000002"));
        var body = Body(discord, "POST");
        var everyone = await CallAsync(server, "create_invite", ("channelId", ChannelId.ToString()), ("roleIds", GuildId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Gives roles: 555000000000000001, 555000000000000002", text, StringComparison.Ordinal);
        Assert.Equal([555000000000000001UL, 555000000000000002UL], body.GetProperty("role_ids").EnumerateArray().Select(r => r.GetUInt64()));
        Assert.True(everyone.IsError);
        Assert.Contains("@everyone", everyone.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_invites_can_ask_for_the_event_an_invite_points_to()
    {
        var invite = FakeDiscordHandler.InviteJson("abc123", ChannelId).TrimEnd().TrimEnd('}')
            + ",\"guild_scheduled_event\":{\"id\":\"777000000000000001\",\"guild_id\":\"" + GuildId + "\",\"channel_id\":null,\"name\":\"Movie night\",\"scheduled_start_time\":\"2027-01-15T18:00:00+00:00\",\"privacy_level\":2,\"status\":1,\"entity_type\":3,\"entity_metadata\":{\"location\":\"Park\"}}}";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/invites/abc123", invite);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_invites", ("inviteCode", "abc123"), ("eventId", "777000000000000001"));
        var alone = await CallAsync(server, "get_invites", ("eventId", "777000000000000001"));

        Assert.False(isError, text);
        Assert.Contains("Event: Movie night (ID: 777000000000000001)", text, StringComparison.Ordinal);
        Assert.Contains("guild_scheduled_event_id=777000000000000001", discord.Requests.First().PathAndQuery, StringComparison.Ordinal);
        Assert.True(alone.IsError);
        Assert.Contains("goes with inviteCode", alone.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invite_discord_calls_unknown_may_be_one_the_bot_may_not_delete()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/invites/abc123", FakeDiscordHandler.InviteJson("abc123", ChannelId))
            .On(HttpMethod.Delete, "/invites/abc123", FakeDiscordHandler.Error(10006, "Unknown Invite"), System.Net.HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_invite", ("inviteCode", "abc123"));

        Assert.True(isError);
        Assert.Contains("No such invite, or it has run out. Discord also uses this error when a permission is missing; this tool needs: Manage Channels", text, StringComparison.Ordinal);
    }
}
