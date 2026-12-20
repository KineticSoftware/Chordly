using Chordly.Channels;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Channel lines in list output.</summary>
public class ChannelDescriptionsTests
{
    [Fact]
    public async Task A_single_channel_line_names_its_type_and_id()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        var channel = await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), GuildId, ChannelId, CancellationToken.None);

        Assert.Equal($"- TEXT channel: general (ID: {ChannelId})", ChannelDescriptions.Line(channel));
    }
}
