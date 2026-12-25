using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Channel lines in list output.</summary>
public class ChannelDescriptionsTests
{
    [Fact]
    public async Task A_single_channel_line_names_its_type_and_id()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        var channel = await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Equal($"- TEXT channel: general (ID: {ChannelId})", ChannelDescriptions.Line(channel));
    }

    [Fact]
    public async Task The_list_is_filtered_and_says_why_it_is_empty()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels",
            $"[{FakeDiscordHandler.ChannelJson(1, 4, GuildId, "Info")},{FakeDiscordHandler.ChannelJson(2, 0, GuildId, "General", parentId: 1)}]");
        var channels = await discord.CreateClient().GetGuildChannelsAsync(GuildId, cancellationToken: CancellationToken.None);

        Assert.Equal("Retrieved 1 channels:\n- TEXT channel: General (ID: 2)", ChannelDescriptions.Filtered(channels, new(GuildId), "TEXT", new(1), "gen"));
        Assert.Equal("No channels match.", ChannelDescriptions.Filtered(channels, new(GuildId), "VOICE", null, null));
        Assert.Equal("The server has no channels.", ChannelDescriptions.Filtered([], new(GuildId), null, null, null));
        Assert.Throws<McpException>(() => ChannelDescriptions.Filtered(channels, new(GuildId), null, new(2), null));
    }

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
