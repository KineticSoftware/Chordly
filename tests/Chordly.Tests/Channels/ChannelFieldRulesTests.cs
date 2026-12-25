using System.Text.Json.Nodes;
using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Which kind of channel each editable field belongs to.</summary>
public class ChannelFieldRulesTests
{
    private const int Text = 0, Voice = 2, Category = 4, Stage = 13;

    private static async Task<IGuildChannel> ChannelAsync(string json)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", json);
        return await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);
    }

    private static string Kind(int type) => FakeDiscordHandler.ChannelJson(ChannelId, type, GuildId, "c");

    [Theory]
    [InlineData(Text, "bitrate", "only apply to a voice or stage channel")]
    [InlineData(Text, "default_sort_order", "only apply to forums")]
    [InlineData(Category, "default_thread_rate_limit_per_user", "only apply to a text, announcement or forum channel")]
    [InlineData(Voice, "default_auto_archive_duration", "only apply to a text, announcement or forum channel")]
    [InlineData(Text, "invitable", "only apply to a thread")]
    [InlineData(Text, "archived", "only apply to a thread or forum post")]
    public async Task A_field_of_another_kind_of_channel_is_refused(int type, string field, string expected)
    {
        var channel = await ChannelAsync(Kind(type));

        var ex = Assert.Throws<McpException>(() => ChannelFieldRules.Require(channel, new JsonObject { [field] = 1 }, pinned: null, tags: null));

        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Text, "default_auto_archive_duration")]
    [InlineData(Voice, "bitrate")]
    [InlineData(Stage, "video_quality_mode")]
    [InlineData(Category, "name")]
    public async Task A_field_the_channel_has_passes(int type, string field)
    {
        var channel = await ChannelAsync(Kind(type));

        Assert.Null(Record.Exception(() => ChannelFieldRules.Require(channel, new JsonObject { [field] = 1 }, pinned: null, tags: null)));
    }

    [Fact]
    public async Task A_thread_has_no_position_and_only_a_private_one_can_be_invitable()
    {
        var thread = await ChannelAsync(FakeDiscordHandler.ThreadJson(ChannelId, 1, "t"));

        var moved = Assert.Throws<McpException>(() => ChannelFieldRules.Require(thread, new JsonObject { ["position"] = 1 }, null, null));
        var invitable = Assert.Throws<McpException>(() => ChannelFieldRules.Require(thread, new JsonObject { ["invitable"] = true }, null, null));

        Assert.Contains("is a thread", moved.Message, StringComparison.Ordinal);
        Assert.Contains("is a public thread", invitable.Message, StringComparison.Ordinal);
    }
}
