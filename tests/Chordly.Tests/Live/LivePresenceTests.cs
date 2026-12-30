using System.Text.Json;
using Chordly.Tests.Support;
using NetCord;
using NetCord.Gateway;

namespace Chordly.Tests.Live;

/// <summary>How the live run hears another bot's status, against a stand-in for Discord's gateway.</summary>
public class LivePresenceTests
{
    private const string User = "222222222222222222";

    private static readonly TimeSpan s_short = TimeSpan.FromMilliseconds(400), s_long = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task A_status_and_its_text_are_heard()
    {
        using var gateway = new FakeGateway(new FakeDiscordHandler());
        var connecting = LivePresence.ConnectAsync(gateway, FakeDiscordHandler.Token);
        await gateway.ConnectAsync();
        await using (var presence = await connecting)
        {
            Assert.False(await presence.HearsAsync(User, UserStatusType.Idle, null, s_short));

            gateway.Push(Shown(User, "idle", "grün"));
            Assert.True(await presence.HearsAsync(User, UserStatusType.Idle, "grün", s_long));
            Assert.False(await presence.HearsAsync(User, UserStatusType.Idle, "rot", s_short));

            gateway.Push(Shown(User, "offline", null));
            Assert.True(await presence.HearsAsync(User, UserStatusType.Offline, null, s_long));
        }

        Assert.True(gateway.Closed);
    }

    [Theory]
    [InlineData(ApplicationFlags.GatewayMessageContentLimited | ApplicationFlags.Embedded, true, ApplicationFlags.GatewayMessageContentLimited | ApplicationFlags.GatewayPresenceLimited)]
    [InlineData(ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.GatewayPresenceLimited, false, ApplicationFlags.GatewayGuildUsersLimited)]
    public void Only_the_presence_intent_changes(ApplicationFlags now, bool on, ApplicationFlags sent) => Assert.Equal(sent, LivePresence.With(now, on));

    [Theory]
    [InlineData(ApplicationFlags.GatewayMessageContentLimited, true, false, 1)]
    [InlineData(ApplicationFlags.GatewayPresenceLimited, true, true, 0)]
    [InlineData(ApplicationFlags.GatewayPresenceLimited, false, true, 1)]
    public async Task The_intent_is_switched_only_when_it_has_to_be(ApplicationFlags now, bool on, bool was, int edits)
    {
        var application = $$"""{"id":"1","name":"a","icon":null,"description":"","bot_public":false,"bot_require_code_grant":false,"verify_key":"","team":null,"flags":{{(int)now}}}""";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/applications/@me", application).On(HttpMethod.Patch, "/applications/@me", application);
        using var rest = discord.CreateClient();

        Assert.Equal(was, await LivePresence.SwitchAsync(rest, on));

        Assert.Equal(edits, discord.Requests.Count(request => request.Method == HttpMethod.Patch));
    }

    /// <summary>What Discord sends when a user is shown in another way.</summary>
    /// <param name="user">ID of the user.</param>
    /// <param name="status">The status.</param>
    /// <param name="text">The custom status, or null for none.</param>
    /// <returns>The gateway event.</returns>
    internal static string Shown(string user, string status, string? text)
    {
        var activities = text is null ? string.Empty : $$"""{"name":"Custom Status","type":4,"state":{{JsonSerializer.Serialize(text)}},"created_at":1700000000000}""";
        return $$"""{"op":0,"s":2,"t":"PRESENCE_UPDATE","d":{"user":{"id":"{{user}}"},"guild_id":"444444444444444444","status":"{{status}}","activities":[{{activities}}],"client_status":{} } }""";
    }
}
