using Chordly.Channels;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>What the channel tools say after a change.</summary>
public class ChannelDescriptionsTests
{
    [Theory]
    [InlineData(0, "Updated text channel: new (ID: 9)", "Deleted TEXT channel: c")]
    [InlineData(4, "Updated category channel: new (ID: 9)", "Deleted category: c")]
    public async Task Changes_are_answered_by_kind(int type, string updated, string deleted)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, type, GuildId, "c"));
        var channel = await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Equal(updated, ChannelDescriptions.Updated(channel, "new", new(9)));
        Assert.Equal(deleted, ChannelDescriptions.Deleted(channel));
    }
}
