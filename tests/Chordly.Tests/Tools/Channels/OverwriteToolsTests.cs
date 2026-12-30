using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Channels;

/// <summary>Channel permission overwrites.</summary>
public class OverwriteToolsTests
{
    private const ulong RoleId = 600000000000000001;

    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong UserId = 222222222222222222;

    private const string GuildIdText = "444444444444444444";

    private const string HeldRoleText = "600000000000000009";

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    private static FakeDiscordHandler WithRoles()
        => new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(RoleId, "Mods")}]");

    private static string ChannelWithOverwrites()
        => $$$"""
        {"id":"{{{ChannelId}}}","type":0,"guild_id":"{{{GuildId}}}","name":"general","position":0,"parent_id":null,
         "permission_overwrites":[{"id":"{{{RoleId}}}","type":0,"allow":"1024","deny":"2048"},{"id":"{{{UserId}}}","type":1,"allow":"0","deny":"64"}]}
        """;

    [Fact]
    public async Task Set_permissions_role_overwrite_accepts_names_and_raw_bits_together()
    {
        var discord = WithRoles()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Put, $"/channels/{ChannelId}/permissions/{RoleId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "set_channel_permissions",
            ("channelId", ChannelId.ToString()), ("targetType", "role"), ("targetId", RoleId.ToString()), ("allowPermissions", "VIEW_CHANNEL, MESSAGE_HISTORY"), ("denyRaw", "2048"));

        Assert.False(isError, text);
        var body = Body(discord, "PUT");
        Assert.Equal("66560", body.GetProperty("allow").ToString());
        Assert.Equal("2048", body.GetProperty("deny").ToString());
        Assert.Equal(0, body.GetProperty("type").GetInt32());
    }

    [Fact]
    public async Task Set_permissions_overwrite_rejects_a_permission_that_is_both_allowed_and_denied()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "set_channel_permissions",
            ("channelId", ChannelId.ToString()), ("targetType", "role"), ("targetId", RoleId.ToString()), ("allowPermissions", "MESSAGE_SEND"), ("denyPermissions", "MESSAGE_SEND"));

        Assert.True(isError);
        Assert.Contains("both allowed and denied", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Set_permissions_overwrite_needs_some_permission()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "set_channel_permissions", ("channelId", ChannelId.ToString()), ("targetType", "role"), ("targetId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("at least one allowed or denied", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Set_permissions_overwrite_names_an_unknown_permission()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "set_channel_permissions", ("channelId", ChannelId.ToString()), ("targetType", "role"), ("targetId", RoleId.ToString()), ("allowPermissions", "MAKE_COFFEE"));

        Assert.True(isError);
        Assert.Contains("MAKE_COFFEE", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Set_permissions_overwrite_for_an_unknown_role_is_refused()
    {
        var discord = WithRoles().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "set_channel_permissions", ("channelId", ChannelId.ToString()), ("targetType", "role"), ("targetId", "123456789012345678"), ("denyPermissions", "MESSAGE_SEND"));

        Assert.True(isError);
        Assert.Contains("was not found", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Set_permissions_member_overwrite_uses_the_user_type()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Put, $"/channels/{ChannelId}/permissions/{UserId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "set_channel_permissions", ("channelId", ChannelId.ToString()), ("targetType", "member"), ("targetId", UserId.ToString()), ("denyPermissions", "MESSAGE_SEND"));

        Assert.False(isError, text);
        Assert.Equal(1, Body(discord, "PUT").GetProperty("type").GetInt32());
    }

    [Theory]
    [InlineData("VIEW_CHANNEL", 0)]
    [InlineData("MANAGE_CHANNEL", 0)]
    [InlineData("MANAGE_ROLES", 0)]
    [InlineData("CONNECT", 2)]
    [InlineData("CONNECT", 13)]
    public async Task The_bot_will_not_lock_itself_out(string denied, int type)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, type, GuildId, "general"))
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null,"bot":true}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "set_channel_permissions",
            ("channelId", ChannelId.ToString()), ("targetType", "member"), ("targetId", FakeDiscordHandler.BotId.ToString()), ("denyPermissions", denied));

        Assert.True(isError);
        Assert.Contains("Refusing to deny the bot itself", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Put);
    }

    [Theory]
    [InlineData(GuildIdText, "VIEW_CHANNEL", 0)]
    [InlineData(HeldRoleText, "MANAGE_ROLES", 0)]
    [InlineData(GuildIdText, "CONNECT", 2)]
    [InlineData(HeldRoleText, "CONNECT", 13)]
    public async Task The_bot_will_not_lock_itself_out_through_a_role_it_holds(string role, string denied, int channelType)
    {
        var discord = WithRoles()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, channelType, GuildId, "general"))
            .On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"bot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot", bot: true).Replace("[\"1\"]", $"[\"{HeldRoleText}\"]", StringComparison.Ordinal))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(GuildId, "@everyone")},{FakeDiscordHandler.RoleJson(ulong.Parse(HeldRoleText), "Bot")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "set_channel_permissions",
            ("channelId", ChannelId.ToString()), ("targetType", "role"), ("targetId", role), ("denyPermissions", denied));

        Assert.True(isError);
        Assert.Contains("Refusing to deny", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Remove_permissions_checks_the_target_type_and_deletes()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", ChannelWithOverwrites())
            .On(HttpMethod.Delete, $"/channels/{ChannelId}/permissions/{RoleId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "remove_channel_permissions", ("channelId", ChannelId.ToString()), ("targetType", "role"), ("targetId", RoleId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Deleted the role overwrite", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Remove_permissions_with_the_wrong_type_deletes_nothing()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", ChannelWithOverwrites());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "remove_channel_permissions", ("channelId", ChannelId.ToString()), ("targetType", "member"), ("targetId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("no member overwrite", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Remove_permissions_rejects_an_unknown_target_type()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "remove_channel_permissions", ("channelId", ChannelId.ToString()), ("targetType", "group"), ("targetId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("'role' or 'member'", text, StringComparison.Ordinal);
    }
}
