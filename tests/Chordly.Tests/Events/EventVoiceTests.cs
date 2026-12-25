using Chordly.Events;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Events;

/// <summary>The channel of a voice or stage event.</summary>
public class EventVoiceTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(13, true)]
    [InlineData(0, false)]
    public async Task Only_voice_and_stage_channels_hold_events(int type, bool allowed)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/channels/5", FakeDiscordHandler.ChannelJson(5, type, GuildId, "room"));

        var check = () => EventVoice.RequireAsync(discord.CreateClient(), new(GuildId), new(5), TestContext.Current.CancellationToken);

        if (allowed)
        {
            await check();
        }
        else
        {
            Assert.Equal("Channel 5 is not a voice or stage channel.", (await Assert.ThrowsAsync<McpException>(check)).Message);
        }
    }
}
