using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Members;

/// <summary>Member lookup, editing, moderation (kick, ban, timeout) and voice state.</summary>
public class MemberToolsTests
{
    private const ulong RoleA = 600000000000000001;

    private const ulong UserId = 222222222222222222;

    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong RoleB = 600000000000000002;

    private const ulong StageId = 900000000000000001;

    private const ulong VoiceId = 555000000000000002;

    private static FakeDiscordHandler Roles()
        => new FakeDiscordHandler().On(
            HttpMethod.Get,
            $"/guilds/{GuildId}/roles",
            $"[{FakeDiscordHandler.RoleJson(GuildId, "@everyone", position: 0)},{FakeDiscordHandler.RoleJson(RoleA, "Mods", color: 16711680, position: 3, permissions: 8192)},{FakeDiscordHandler.RoleJson(RoleB, "Guests", position: 1)}]");

    private static FakeDiscordHandler WithMember(FakeDiscordHandler discord)
        => discord.On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"));

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    private static string Search => $"/guilds/{GuildId}/members/search";

    private static string Voice(string name = "Lounge", int type = 2) => FakeDiscordHandler.ChannelJson(VoiceId, type, GuildId, name);

    [Theory]
    [InlineData("addRoleIds", "PUT", "gave roles Mods")]
    [InlineData("removeRoleIds", "DELETE", "removed roles Mods")]
    public async Task Edit_member_adds_and_removes_roles_through_the_member_role_route(string field, string method, string expected)
    {
        var route = $"/guilds/{GuildId}/members/{UserId}/roles/{RoleA}";
        var discord = WithMember(Roles()).On(new HttpMethod(method), route, string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), (field, RoleA.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Updated dana (ID: {UserId}): {expected}.", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.Method.Method == method && r.PathAndQuery == route);
    }

    [Fact]
    public async Task Edit_member_refuses_unknown_roles_the_everyone_role_and_the_same_role_twice()
    {
        var discord = WithMember(Roles());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var unknown = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("addRoleIds", "123456789012345678"));
        var everyone = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("addRoleIds", GuildId.ToString()));
        var both = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("addRoleIds", RoleA.ToString()), ("removeRoleIds", RoleA.ToString()));

        Assert.Contains("was not found", unknown.Text, StringComparison.Ordinal);
        Assert.Contains("@everyone", everyone.Text, StringComparison.Ordinal);
        Assert.Contains("both addRoleIds and removeRoleIds", both.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task A_403_on_a_role_change_names_manage_roles()
    {
        var discord = WithMember(Roles())
            .On(HttpMethod.Put, $"/guilds/{GuildId}/members/{UserId}/roles/{RoleA}", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("addRoleIds", RoleA.ToString()));

        Assert.True(isError);
        Assert.Contains("Manage Roles", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_50001_on_a_role_change_also_names_the_permission()
    {
        // Real Discord answers a role change without Manage Roles with 50001, not 50013 (finding F-019).
        var discord = WithMember(Roles())
            .On(HttpMethod.Put, $"/guilds/{GuildId}/members/{UserId}/roles/{RoleA}", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("addRoleIds", RoleA.ToString()));

        Assert.True(isError);
        Assert.Contains("50001", text, StringComparison.Ordinal);
        Assert.Contains("Manage Roles", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kick_member_names_the_user()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/members/{UserId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "kick_member", ("userId", UserId.ToString()), ("reason", "spam"));

        Assert.False(isError, text);
        Assert.Contains($"Kicked user dana (ID: {UserId})", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ban_member_sends_the_message_deletion_window()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Put, $"/guilds/{GuildId}/bans/{UserId}", "{}", HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "ban_member", ("userId", UserId.ToString()), ("deleteMessageSeconds", 3600));

        Assert.False(isError, text);
        Assert.Contains("deleted their messages from the last 3600 seconds", text, StringComparison.Ordinal);
        Assert.Equal(3600, Body(discord, "PUT").GetProperty("delete_message_seconds").GetInt32());
    }

    [Fact]
    public async Task Ban_member_rejects_a_deletion_window_over_seven_days()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "ban_member", ("userId", UserId.ToString()), ("deleteMessageSeconds", 604801));

        Assert.True(isError);
        Assert.Contains("between 0 and 604800", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Unban_member_calls_the_ban_route()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Delete, $"/guilds/{GuildId}/bans/{UserId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "unban_member", ("userId", UserId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Unbanned user {UserId}", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_bans_lists_users_with_reasons_and_honours_the_limit()
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Get,
            $"/guilds/{GuildId}/bans",
            $"[{FakeDiscordHandler.BanJson(UserId, "dana", "spam")},{FakeDiscordHandler.BanJson(333000000000000001, "erin", null)}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_bans", ("limit", 5));

        Assert.False(isError, text);
        Assert.Contains($"- dana (ID: {UserId}) | Reason: spam", text, StringComparison.Ordinal);
        Assert.Contains("erin", text, StringComparison.Ordinal);
        Assert.Contains("none given", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_bans_says_so_when_nobody_is_banned()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/bans", "[]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_bans");

        Assert.Equal("No banned users found.", text);
    }

    [Fact]
    public async Task Timeout_sets_an_end_time_in_the_future()
    {
        var discord = WithMember(new FakeDiscordHandler()).On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("timeoutMinutes", 10));

        Assert.False(isError, text);
        var until = DateTimeOffset.Parse(Body(discord, "PATCH").GetProperty("communication_disabled_until").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange((until - DateTimeOffset.UtcNow).TotalSeconds, 590, 610);
        Assert.Contains("timed out until", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(40321)]
    public async Task Timeout_rejects_durations_outside_zero_to_28_days(int minutes)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("timeoutMinutes", minutes));

        Assert.True(isError);
        Assert.Contains("between 0 and 40320", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_timeout_of_zero_minutes_sends_an_explicit_null()
    {
        var discord = WithMember(new FakeDiscordHandler()).On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("timeoutMinutes", 0));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal(JsonValueKind.Null, body.GetProperty("communication_disabled_until").ValueKind);
    }

    [Fact]
    public async Task A_nickname_for_another_member_patches_that_member()
    {
        var discord = WithMember(new FakeDiscordHandler())
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana", "Danny"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("nickname", "Danny"));

        Assert.False(isError, text);
        Assert.Contains("nickname set to 'Danny'", text, StringComparison.Ordinal);
        Assert.Equal("Danny", Body(discord, "PATCH").GetProperty("nick").GetString());
    }

    [Fact]
    public async Task A_nickname_on_the_bot_itself_uses_the_at_me_route_and_empty_resets()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot"))
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", FakeDiscordHandler.BotId.ToString()), ("nickname", ""));

        Assert.False(isError, text);
        Assert.Contains("nickname reset", text, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, Body(discord, "PATCH").GetProperty("nick").ValueKind);
    }

    [Fact]
    public async Task A_nickname_over_32_characters_is_rejected()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("nickname", new string('x', 33)));

        Assert.True(isError);
        Assert.Contains("at most 32", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_hierarchy_403_on_kick_names_kick_members()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "kick_member", ("userId", UserId.ToString()));

        Assert.True(isError);
        Assert.Contains("Kick Members", text, StringComparison.Ordinal);
        Assert.Contains("role is above", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_member_needs_at_least_one_change()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()));

        Assert.True(isError);
        Assert.Contains("Nothing to change", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Edit_member_sends_every_field_given_in_one_patch_plus_the_role_calls()
    {
        const ulong voice = 555000000000000002;
        var discord = WithMember(Roles())
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, $"/channels/{voice}", FakeDiscordHandler.ChannelJson(voice, 2, GuildId, "Lounge"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Put, $"/guilds/{GuildId}/members/{UserId}/roles/{RoleA}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "edit_member",
            ("userId", UserId.ToString()), ("nickname", "Danny"), ("addRoleIds", RoleA.ToString()), ("voiceChannelId", voice.ToString()), ("mute", true), ("deafen", false), ("timeoutMinutes", 5));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal("Danny", body.GetProperty("nick").GetString());
        Assert.Equal(voice.ToString(), body.GetProperty("channel_id").ToString());
        Assert.True(body.GetProperty("mute").GetBoolean());
        Assert.False(body.GetProperty("deaf").GetBoolean());
        Assert.True(body.TryGetProperty("communication_disabled_until", out _));
        Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch);
        Assert.Contains("moved to voice channel", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_voice_channel_disconnects_and_a_text_channel_is_refused()
    {
        var discord = WithMember(new FakeDiscordHandler())
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var disconnect = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("voiceChannelId", ""));
        var text = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("voiceChannelId", ChannelId.ToString()));

        Assert.False(disconnect.IsError, disconnect.Text);
        Assert.Equal(JsonValueKind.Null, Body(discord, "PATCH").GetProperty("channel_id").ValueKind);
        Assert.Contains("disconnected from voice", disconnect.Text, StringComparison.Ordinal);
        Assert.True(text.IsError);
        Assert.Contains("not a voice or stage channel", text.Text, StringComparison.Ordinal);
        Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task Banning_several_users_uses_the_bulk_route_and_reports_failures()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/bulk-ban", """{"banned_users":["11","12"],"failed_users":["13"]}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "ban_member", ("userIds", "11, 12, 13"), ("deleteMessageSeconds", 60), ("reason", "raid"));

        Assert.False(isError, text);
        Assert.Contains("Banned 2 of 3 users", text, StringComparison.Ordinal);
        Assert.Contains("Could not ban: 13", text, StringComparison.Ordinal);
        Assert.Equal(3, Body(discord, "POST").GetProperty("user_ids").GetArrayLength());
    }

    [Theory]
    [InlineData("11", null, "2 to 200 different users")]
    [InlineData("11,11", null, "2 to 200 different users")]
    [InlineData("11,12", "13", "not both")]
    public async Task Bulk_ban_checks_its_arguments(string ids, string? alsoUserId, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var args = alsoUserId is null ? new (string, object?)[] { ("userIds", ids) } : [("userIds", ids), ("userId", alsoUserId)];

        var (isError, text) = await CallAsync(server, "ban_member", args);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Get_bans_for_one_user_says_whether_they_are_banned()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/bans/{UserId}", FakeDiscordHandler.BanJson(UserId, "dana", "spam"))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/bans/333000000000000001", FakeDiscordHandler.Error(10026, "Unknown Ban"), HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var banned = await CallAsync(server, "get_bans", ("userId", UserId.ToString()));
        var free = await CallAsync(server, "get_bans", ("userId", "333000000000000001"));

        Assert.Contains("dana", banned.Text, StringComparison.Ordinal);
        Assert.Contains("Reason: spam", banned.Text, StringComparison.Ordinal);
        Assert.Equal("User 333000000000000001 is not banned.", free.Text);
    }

    [Fact]
    public async Task A_name_query_finds_candidates_by_prefix()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Search,
            $"[{FakeDiscordHandler.MemberJson(UserId, "alice", "Ally", "Alice A")},{FakeDiscordHandler.MemberJson(UserId + 1, "alina")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("query", "ali"), ("limit", 5));

        Assert.False(isError, text);
        Assert.Contains("Retrieved 2 members", text, StringComparison.Ordinal);
        Assert.Contains($"alice (ID: {UserId}) global name: Alice A, nickname: Ally", text, StringComparison.Ordinal);
        var request = Assert.Single(discord.Requests);
        Assert.Contains("query=ali", request.PathAndQuery, StringComparison.Ordinal);
        Assert.Contains("limit=5", request.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_numeric_query_is_looked_up_as_an_id_first()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "alice"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("query", UserId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Retrieved 1 members", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.PathAndQuery.Contains("/search", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_numeric_query_falls_back_to_name_search_when_the_id_is_not_a_member()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Search, $"[{FakeDiscordHandler.MemberJson(UserId, "1234567890123456")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("query", "1234567890123456"));

        Assert.False(isError, text);
        Assert.Contains("Retrieved 1 members", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_query_with_no_match_says_so()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Search, "[]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("query", "zzz"));

        Assert.False(isError, text);
        Assert.Contains("No members found matching 'zzz'", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("limit", 1001, "between 1 and 1000")]
    [InlineData("includeVoiceState", true, "needs userId")]
    public async Task Member_arguments_are_validated_before_calling_discord(string key, object value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("query", "x"), (key, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_user_id_and_a_query_together_are_refused()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("userId", UserId.ToString()), ("query", "x"));

        Assert.True(isError);
        Assert.Contains("not both", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_user_or_query_a_page_of_members_is_listed_after_the_cursor()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members",
            $"[{FakeDiscordHandler.MemberJson(UserId, "alice")},{FakeDiscordHandler.MemberJson(UserId + 1, "bob")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("limit", 2), ("after", "5"));

        Assert.False(isError, text);
        Assert.Contains("Retrieved 2 members", text, StringComparison.Ordinal);
        Assert.Contains("after=5", discord.Requests[0].PathAndQuery, StringComparison.Ordinal);
    }

    private static string Counts => $"/guilds/{GuildId}/roles/member-counts";

    private static FakeDiscordHandler RoleMembers()
        => Roles().On(HttpMethod.Get, Counts, $$"""{"{{RoleA}}":2}""").On(HttpMethod.Get, $"/guilds/{GuildId}/members",
            $"[{FakeDiscordHandler.MemberJson(UserId, "alice", roles: $"\"{RoleA}\"")},{FakeDiscordHandler.MemberJson(UserId + 1, "bob")},{FakeDiscordHandler.MemberJson(UserId + 2, "carol", roles: $"\"{RoleB}\",\"{RoleA}\"")}]");

    [Fact]
    public async Task A_role_id_lists_only_the_members_who_have_that_role()
    {
        var discord = RoleMembers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("roleId", RoleA.ToString()), ("limit", 10));

        Assert.False(isError, text);
        Assert.Contains($"Retrieved 2 members with the role Mods (ID: {RoleA}):", text, StringComparison.Ordinal);
        Assert.Contains("alice", text, StringComparison.Ordinal);
        Assert.Contains("carol", text, StringComparison.Ordinal);
        Assert.DoesNotContain("bob", text, StringComparison.Ordinal);
        Assert.Contains("2 members have this role in total.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("There are more", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_role_listing_stops_at_the_limit_and_says_how_to_continue()
    {
        var discord = RoleMembers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("roleId", RoleA.ToString()), ("limit", 1));

        Assert.False(isError, text);
        Assert.Contains("Retrieved 1 members with the role Mods", text, StringComparison.Ordinal);
        Assert.Contains($"call again with after={UserId}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("carol", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_role_is_refused_and_a_cursor_past_the_last_holder_says_there_are_no_more()
    {
        var discord = RoleMembers();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var nobody = await CallAsync(server, "get_members", ("roleId", "555555555555555555"));
        discord.On(HttpMethod.Get, $"/guilds/{GuildId}/members", $"[{FakeDiscordHandler.MemberJson(UserId + 1, "bob")}]");
        var rest = await CallAsync(server, "get_members", ("roleId", RoleA.ToString()), ("after", (UserId + 2).ToString()));

        Assert.True(nobody.IsError);
        Assert.Contains("was not found", nobody.Text, StringComparison.Ordinal);
        Assert.Contains($"None of the 1 members scanned after {UserId + 2} have the role Mods (ID: {RoleA}).", rest.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_role_nobody_has_is_answered_from_the_counts_without_scanning_the_members()
    {
        var discord = Roles().On(HttpMethod.Get, Counts, $$"""{"{{RoleB}}":3}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("roleId", RoleA.ToString()));

        Assert.False(isError, text);
        Assert.Equal($"No members have the role Mods (ID: {RoleA}).", text);
        Assert.DoesNotContain(discord.Requests, r => r.PathAndQuery.StartsWith($"/guilds/{GuildId}/members", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_role_scan_stops_after_twenty_thousand_members_and_says_where_to_continue()
    {
        var page = "[" + string.Join(",", Enumerable.Range(0, 1000).Select(i => FakeDiscordHandler.MemberJson(UserId + (ulong)i, $"user{i}"))) + "]";
        var discord = Roles().On(HttpMethod.Get, Counts, $$"""{"{{RoleA}}":5}""").On(HttpMethod.Get, $"/guilds/{GuildId}/members", page);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("roleId", RoleA.ToString()));

        Assert.False(isError, text);
        Assert.Contains("None of the 20000 members scanned have the role Mods", text, StringComparison.Ordinal);
        Assert.Contains("5 members have this role in total.", text, StringComparison.Ordinal);
        Assert.Contains($"Stopped after scanning 20000 members (up to ID {UserId + 999}), not the whole list: call again with after={UserId + 999} to continue.", text, StringComparison.Ordinal);
        Assert.Equal(20, discord.Requests.Count(r => r.PathAndQuery.StartsWith($"/guilds/{GuildId}/members", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("userId", "222222222222222222", "on its own")]
    [InlineData("query", "x", "on its own")]
    public async Task A_role_id_cannot_be_combined_with_a_user_or_a_name(string key, string value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("roleId", RoleA.ToString()), (key, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task The_everyone_role_is_refused_as_a_role_filter()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("roleId", GuildId.ToString()));

        Assert.True(isError);
        Assert.Contains("@everyone", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task One_member_shows_names_and_roles()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "alice", "Ally", "Alice A"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("userId", UserId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Username: alice", text, StringComparison.Ordinal);
        Assert.Contains("Effective name: Ally", text, StringComparison.Ordinal);
        Assert.Contains("Role IDs: 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_member_can_include_the_voice_state_or_say_they_are_not_in_voice()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "alice"))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/voice-states/{UserId}",
                $$"""{"guild_id":"{{GuildId}}","channel_id":"555000000000000002","user_id":"{{UserId}}","session_id":"s","deaf":false,"mute":true,"self_deaf":false,"self_mute":false,"suppress":false}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var inVoice = await CallAsync(server, "get_members", ("userId", UserId.ToString()), ("includeVoiceState", true));
        discord.On(HttpMethod.Get, $"/guilds/{GuildId}/voice-states/{UserId}", FakeDiscordHandler.Error(10065, "Unknown Voice State"), HttpStatusCode.NotFound);
        var away = await CallAsync(server, "get_members", ("userId", UserId.ToString()), ("includeVoiceState", true));

        Assert.False(inVoice.IsError, inVoice.Text);
        Assert.Contains("Voice: channel 555000000000000002, server-muted: True", inVoice.Text, StringComparison.Ordinal);
        Assert.Contains("Voice: not in a voice channel", away.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_user_who_is_not_a_member_is_described_from_their_account()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.Error(10007, "Unknown Member"), HttpStatusCode.NotFound)
            .On(HttpMethod.Get, $"/users/{UserId}", $$"""{"id":"{{UserId}}","username":"carol","discriminator":"0","global_name":"Carol","avatar":null}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("userId", UserId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Not a member of this server. Account: carol", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_user_is_explained()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.Error(10007, "Unknown Member"), HttpStatusCode.NotFound)
            .On(HttpMethod.Get, $"/users/{UserId}", FakeDiscordHandler.Error(10013, "Unknown User"), HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("userId", UserId.ToString()));

        Assert.True(isError);
        Assert.Contains("No such member or user", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_voice_state_lets_a_member_speak_on_a_stage_and_the_bot_itself_too()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{StageId}", FakeDiscordHandler.ChannelJson(StageId, 13, GuildId, "Stage"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/voice-states/{UserId}", string.Empty, HttpStatusCode.NoContent)
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/voice-states/@me", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var member = await CallAsync(server, "edit_voice_state", ("channelId", StageId.ToString()), ("suppress", false), ("userId", UserId.ToString()));
        var self = await CallAsync(server, "edit_voice_state", ("channelId", StageId.ToString()), ("suppress", true));

        Assert.False(member.IsError, member.Text);
        Assert.False(self.IsError, self.Text);
        Assert.Contains("allowed to speak", member.Text, StringComparison.Ordinal);
        Assert.Contains("The bot is now in the audience", self.Text, StringComparison.Ordinal);
        var patches = discord.Requests.Where(r => r.Method == HttpMethod.Patch).ToList();
        Assert.False(JsonElement.Parse(patches[0].Body!).GetProperty("suppress").GetBoolean());
        Assert.Equal(StageId.ToString(), JsonElement.Parse(patches[1].Body!).GetProperty("channel_id").ToString());
    }

    [Fact]
    public async Task Edit_voice_state_refuses_a_channel_that_is_not_a_stage()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{VoiceId}", Voice());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_voice_state", ("channelId", VoiceId.ToString()), ("suppress", false));

        Assert.True(isError);
        Assert.Contains("is not a stage channel", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task A_user_who_is_not_in_voice_gets_a_clear_message()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.Error(40032, "Target user is not connected to voice."), HttpStatusCode.BadRequest);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("mute", true));

        Assert.True(isError);
        Assert.Contains("not connected to a voice channel", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 1, 5)]
    [InlineData(false, 5, 1)]
    [InlineData(true, 0, 4)]
    public async Task Bypass_verification_turns_one_flag_on_or_off_and_keeps_the_rest(bool bypass, int before, int after)
    {
        var current = FakeDiscordHandler.MemberJson(UserId, "dana").Replace("\"flags\":0", $"\"flags\":{before}", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", current)
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", current);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("bypassVerification", bypass));

        Assert.False(isError, text);
        Assert.Equal(after, Body(discord, "PATCH").GetProperty("flags").GetInt32());
        Assert.Contains(bypass ? "set to bypass verification" : "no longer bypasses verification", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_members_flags_are_shown_so_bypass_verification_can_be_read_back()
    {
        var flagged = FakeDiscordHandler.MemberJson(UserId, "alice").Replace("\"flags\":0", "\"flags\":5", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", flagged);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("userId", UserId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Member flags: DidRejoin, BypassesVerification", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_member_with_no_flags_says_none()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "alice"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("userId", UserId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Member flags: none", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_member_can_be_moved_to_a_stage_channel()
    {
        var discord = WithMember(new FakeDiscordHandler())
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 13, GuildId, "Town hall"))
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "edit_member", ("userId", UserId.ToString()), ("voiceChannelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Equal(ChannelId.ToString(), Body(discord, "PATCH").GetProperty("channel_id").ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_member_list_mentions_the_server_members_intent(bool ofARole)
    {
        // Real Discord answers a member list with 50001 when the intent is off (finding F-041).
        var discord = Roles().On(HttpMethod.Get, $"/guilds/{GuildId}/members", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = ofARole
            ? await CallAsync(server, "get_members", ("roleId", RoleA.ToString()), ("after", "1"))
            : await CallAsync(server, "get_members");

        Assert.True(isError);
        Assert.Contains("50001", text, StringComparison.Ordinal);
        Assert.Contains("Server Members intent", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_member_search_does_not_mention_the_intent_which_it_does_not_need()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/search", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_members", ("query", "da"));

        Assert.True(isError);
        Assert.Contains("50001", text, StringComparison.Ordinal);
        Assert.DoesNotContain("intent", text, StringComparison.Ordinal);
    }
}
