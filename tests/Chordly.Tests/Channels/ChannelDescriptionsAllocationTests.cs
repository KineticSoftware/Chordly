using Chordly.Channels;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Allocation budget for the channel list (R-071).</summary>
public class ChannelDescriptionsAllocationTests
{
    [Fact]
    public async Task A_list_of_five_hundred_channels_costs_little_more_than_the_text_itself()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 500).Select(i => FakeDiscordHandler.ChannelJson((ulong)(800000000000000000 + i), 0, GuildId, $"channel-{i}", position: 500 - i))) + "]";
        var rest = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", json).CreateClient();
        var channels = await rest.GetGuildChannelsAsync(GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var text = ChannelDescriptions.List(channels);

        var bytes = AllocationMeter.PerCall(() => ChannelDescriptions.List(channels), 50);

        // Was about 212,000 bytes (LINQ ordering, a string per line, then string.Join). Now: the final string plus the two small
        // arrays that order the channels (62,000 measured for 52,800 bytes of text).
        Assert.True(bytes <= (text.Length * 2) + 16_000, $"List(500 channels) allocated {bytes} bytes for {text.Length * 2} bytes of text");
        Assert.StartsWith("Retrieved 500 channels:\n- TEXT channel: channel-500 ", text, StringComparison.Ordinal);
    }
}
