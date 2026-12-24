using System.Net;
using System.Text.Json.Nodes;
using Chordly.Identity;
using Chordly.Members;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Members;

/// <summary>Checking and making the changes of <c>edit_member</c>.</summary>
public class MemberEditTests
{
    private const ulong UserId = 222222222222222222;

    private const ulong Role = 600000000000000001;

    private static MemberEdit Read(
        string? nickname = null, string? add = null, string? remove = null, int? timeout = null, string? voice = null, bool? mute = null, bool? deafen = null, bool? bypass = null)
        => MemberEdit.Read(new(GuildId), nickname, add, remove, timeout, voice, mute, deafen, bypass);

    [Fact]
    public void Nothing_to_change_is_refused()
    {
        var error = Assert.Throws<McpException>(() => Read(add: " "));

        Assert.StartsWith("Nothing to change:", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", null, "disconnected from voice")]
    [InlineData("5", 5UL, "moved to voice channel 5")]
    public void An_empty_voice_channel_disconnects(string given, ulong? channel, string said)
    {
        var edit = Read(voice: given);
        JsonObject body = [];
        List<string> changes = [];

        edit.Fill(body, changes, default, DateTimeOffset.UnixEpoch);

        Assert.True(edit.Moves);
        Assert.Equal(channel, edit.VoiceChannel?.Value);
        Assert.Equal(channel?.ToString(), (string?)body["channel_id"]);
        Assert.Equal([said], changes);
    }

    [Fact]
    public void The_shared_fields_are_filled_in_the_order_they_are_reported()
    {
        JsonObject body = [];
        List<string> changes = [];

        Read(timeout: 60, mute: true, deafen: false, bypass: false).Fill(body, changes, GuildUserFlags.BypassesVerification, DateTimeOffset.UnixEpoch);

        Assert.Equal(["communication_disabled_until", "mute", "deaf", "flags"], body.Select(field => field.Key));
        Assert.Equal(["timed out until 1970-01-01 01:00:00Z", "server-muted", "server-undeafened", "no longer bypasses verification"], changes);
        Assert.Equal(0, (int)body["flags"]!);
    }

    [Fact]
    public async Task A_missing_role_stops_the_edit_before_anything_is_changed()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", "[]");
        var rest = discord.CreateClient();

        var error = await Assert.ThrowsAsync<McpException>(
            () => Read(nickname: "Dee", remove: Role.ToString()).SendAsync(rest, new BotUser(rest), new(GuildId), new(UserId), null, TestContext.Current.CancellationToken));

        Assert.Equal($"Role {Role} was not found in server {GuildId}.", error.Message);
        Assert.All(discord.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public async Task A_change_of_roles_names_them_and_sends_no_member_patch()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{UserId}", FakeDiscordHandler.MemberJson(UserId, "dana"))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(Role, "Mods")}]")
            .On(HttpMethod.Put, $"/guilds/{GuildId}/members/{UserId}/roles/{Role}", string.Empty, HttpStatusCode.NoContent);
        var rest = discord.CreateClient();

        var (member, changes) = await Read(add: Role.ToString()).SendAsync(rest, new BotUser(rest), new(GuildId), new(UserId), null, TestContext.Current.CancellationToken);

        Assert.Equal("dana", member.Username);
        Assert.Equal(["gave roles Mods"], changes);
        Assert.DoesNotContain(discord.Requests, request => request.Method == HttpMethod.Patch);
    }
}
