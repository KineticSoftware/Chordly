using System.Text.Json.Nodes;
using Chordly.Tests.Support;
using NetCord.Gateway;

namespace Chordly.Tests.Live;

/// <summary>How the member bot joins a voice channel, against a stand-in for Discord's gateway.</summary>
public class LiveMemberVoiceTests
{
    private const string Guild = "100000000000000007", Channel = "100000000000000008";

    [Fact]
    public async Task The_bot_joins_a_channel_and_leaves_it_at_the_end()
    {
        using var gateway = new FakeGateway(new FakeDiscordHandler());
        var connecting = LiveMemberVoice.ConnectAsync(gateway, FakeDiscordHandler.Token, Guild);
        await gateway.ConnectAsync();
        await using (var voice = await connecting)
        {
            await voice.JoinAsync(Channel);
            Assert.Equal((Guild, Channel), Where(gateway));
        }

        Assert.Equal((Guild, null), Where(gateway));
        Assert.True(gateway.Closed);
    }

    [Fact]
    public async Task A_connection_that_fails_is_not_kept()
    {
        using var gateway = new FakeGateway(new FakeDiscordHandler()) { OpenFailure = new HttpRequestException("no way") };

        await Assert.ThrowsAsync<HttpRequestException>(() => LiveMemberVoice.ConnectAsync(gateway, FakeDiscordHandler.Token, Guild));
    }

    [Fact]
    public void No_privileged_intent_is_asked_for()
    {
        Assert.Equal(GatewayIntents.Guilds | GatewayIntents.GuildVoiceStates, LiveMemberVoice.Intents);
        using var client = new LiveMemberVoice.Gateways(LiveMemberVoice.Intents).Create(FakeDiscordHandler.Token, presence: null);
        Assert.Equal(FakeDiscordHandler.BotId, client.Id);
    }

    /// <summary>The server and channel of the last voice state update (opcode 4). A channel that is left out would change nothing.</summary>
    private static (string?, string?) Where(FakeGateway gateway)
    {
        var state = gateway.Sent.Select(sent => JsonNode.Parse(sent)!).Last(sent => (int?)sent["op"] == 4)["d"]!.AsObject();
        Assert.True(state.ContainsKey("channel_id"));
        return (state["guild_id"]?.ToString(), state["channel_id"]?.ToString());
    }
}
