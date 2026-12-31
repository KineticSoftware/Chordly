using System.Text.Json.Nodes;
using Chordly.Tests.Support;
using NetCord.Gateway;

namespace Chordly.Tests.Live;

/// <summary>The gateway side of the live run's voice steps, against a stand-in for Discord's gateway.</summary>
public class LiveVoiceTests
{
    private const string Guild = "100000000000000007", Channel = "100000000000000008";

    [Fact]
    public async Task The_bot_joins_a_channel_and_leaves_it_at_the_end()
    {
        using var gateway = new FakeGateway(new FakeDiscordHandler());

        await using (var voice = await ConnectAsync(gateway))
        {
            await voice.JoinAsync(Channel);
            Assert.Equal(Channel, Text(States(gateway)[^1]["channel_id"]));
        }

        var left = States(gateway)[^1];
        Assert.Equal(Guild, Text(left["guild_id"]));
        Assert.True(left.ContainsKey("channel_id")); // left out, Discord would not take the bot out of the channel
        Assert.Null(left["channel_id"]);
        Assert.True(gateway.Closed);
    }

    [Fact]
    public async Task It_is_kept_when_the_bot_itself_is_taken_out_of_voice()
    {
        using var gateway = new FakeGateway(new FakeDiscordHandler());
        await using var voice = await ConnectAsync(gateway);

        gateway.Push(VoiceState("123456789012345678", "null"));
        gateway.Push(VoiceState(FakeDiscordHandler.BotId.ToString(), $"\"{Channel}\""));
        gateway.Push(Status("\"after\""));
        Assert.True(await voice.HearsStatusAsync(Channel, "after"));
        Assert.Empty(voice.Losses);

        gateway.Push(VoiceState(FakeDiscordHandler.BotId.ToString(), "null"));
        gateway.Push(Status("\"later\""));
        Assert.True(await voice.HearsStatusAsync(Channel, "later"));
        Assert.EndsWith("in no voice channel", voice.Losses, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_voice_channels_status_line_is_heard_when_it_is_set_and_when_it_is_cleared()
    {
        using var gateway = new FakeGateway(new FakeDiscordHandler());
        await using var voice = await ConnectAsync(gateway);

        gateway.Push(Status("\"grün\""));
        Assert.True(await voice.HearsStatusAsync(Channel, "grün"));

        gateway.Push(Status("null"));
        Assert.True(await voice.HearsStatusAsync(Channel, string.Empty));
    }

    [Fact]
    public async Task A_connection_that_fails_is_not_kept()
    {
        using var gateway = new FakeGateway(new FakeDiscordHandler()) { OpenFailure = new HttpRequestException("no way") };

        await Assert.ThrowsAsync<HttpRequestException>(() => LiveVoice.ConnectAsync(gateway, FakeDiscordHandler.Token, Guild));
    }

    [Fact]
    public void Statuses_and_voice_states_are_asked_for_and_nothing_privileged()
        => Assert.Equal(GatewayIntents.Guilds | GatewayIntents.GuildVoiceStates, LiveVoice.Intents);

    [Fact]
    public void The_run_makes_its_own_client()
    {
        using var client = new LiveVoice.Gateways(LiveVoice.Intents).Create(FakeDiscordHandler.Token, presence: null);

        Assert.Equal(FakeDiscordHandler.BotId, client.Id);
    }

    private static async Task<LiveVoice> ConnectAsync(FakeGateway gateway)
    {
        var connecting = LiveVoice.ConnectAsync(gateway, FakeDiscordHandler.Token, Guild);
        await gateway.ConnectAsync();
        return await connecting;
    }

    /// <summary>An ID, which the client writes as a number.</summary>
    private static string? Text(JsonNode? id) => id?.ToJsonString();

    private static string Status(string status)
        => $$"""{"op":0,"s":2,"t":"VOICE_CHANNEL_STATUS_UPDATE","d":{"id":"{{Channel}}","guild_id":"{{Guild}}","status":{{status}} } }""";

    private static string VoiceState(string user, string channel)
        => $$"""{"op":0,"s":2,"t":"VOICE_STATE_UPDATE","d":{"guild_id":"{{Guild}}","channel_id":{{channel}},"user_id":"{{user}}","session_id":"abc","deaf":false,"mute":false,"self_deaf":false,"self_mute":true,"self_video":false,"suppress":false,"request_to_speak_timestamp":null} }""";

    /// <summary>What the client sent as voice state updates (opcode 4).</summary>
    private static List<JsonObject> States(FakeGateway gateway)
        => [.. gateway.Sent.Select(sent => JsonNode.Parse(sent)!).Where(sent => (int?)sent["op"] == 4).Select(sent => sent["d"]!.AsObject())];
}
