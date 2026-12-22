using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Access;

/// <summary>get_permissions.</summary>
public class PermissionToolsTests
{
    private const ulong UserId = 222222222222222222;

    private const ulong Role = 600000000000000001;

    private static readonly string DefaultGuild = GuildId.ToString();

    // View Channels (1024) and Send Messages (2048).
    private const string ViewAndSend = """{"permissions":"3072"}""";

    [Fact]
    public async Task A_members_server_wide_permissions_are_named()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/permissions/member/{UserId}", ViewAndSend);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_permissions", ("memberId", UserId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Effective permissions of member {UserId} in the server:", text, StringComparison.Ordinal);
        Assert.Contains("View Channels", text, StringComparison.Ordinal);
        Assert.Contains("Send Messages", text, StringComparison.Ordinal);
        Assert.Contains("(3072)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_members_permissions_in_a_channel_use_the_channel_route_without_a_query_by_default()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/permissions/member/{UserId}", ViewAndSend);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_permissions", ("memberId", UserId.ToString()), ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Effective permissions of member {UserId} in channel {ChannelId}:", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/channels/{ChannelId}/permissions/member/{UserId}");
    }

    [Fact]
    public async Task A_roles_permissions_in_a_channel_check_the_channel_and_pass_the_implicit_flag()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/permissions/role/{Role}", ViewAndSend);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_permissions", ("roleId", Role.ToString()), ("channelId", ChannelId.ToString()), ("includeImplicit", true));

        Assert.False(isError, text);
        Assert.Contains($"Effective permissions of role {Role} in channel {ChannelId}:", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/channels/{ChannelId}/permissions/role/{Role}?implicit=true");
    }

    [Fact]
    public async Task No_permissions_reads_as_none()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/permissions/role/{Role}", """{"permissions":"0"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_permissions", ("roleId", Role.ToString()));

        Assert.EndsWith(": none", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_channel_of_another_server_is_refused_before_asking()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, 999999999999999999, "elsewhere"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, _) = await CallAsync(server, "get_permissions", ("memberId", UserId.ToString()), ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.DoesNotContain(discord.Requests, r => r.PathAndQuery.Contains("/permissions/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task The_arguments_must_name_one_subject_and_implicit_needs_a_channel(bool member, bool role, bool implicitFlag)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);
        var args = new List<(string, object?)>();
        if (member)
        {
            args.Add(("memberId", UserId.ToString()));
        }

        if (role)
        {
            args.Add(("roleId", Role.ToString()));
        }

        if (implicitFlag)
        {
            args.Add(("includeImplicit", true));
        }

        var (isError, text) = await CallAsync(server, "get_permissions", [.. args]);

        Assert.True(isError);
        Assert.Contains(implicitFlag ? "channelId" : "one of them", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_answer_without_permissions_is_an_error()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/permissions/member/{UserId}", "{}");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_permissions", ("memberId", UserId.ToString()));

        Assert.True(isError);
        Assert.Contains("no permissions", text, StringComparison.Ordinal);
    }
}
