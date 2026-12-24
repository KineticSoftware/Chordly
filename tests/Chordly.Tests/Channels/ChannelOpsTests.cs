using System.Text.Json.Nodes;
using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Channel edit bodies.</summary>
public class ChannelOpsTests
{
    [Fact]
    public void A_channel_patch_carries_only_the_fields_given()
    {
        var body = ChannelOps.Patch(name: " new ", topic: "", nsfw: true, slowmode: 5, position: 2);

        Assert.Equal("new", body["name"]!.GetValue<string>());
        Assert.Equal(string.Empty, body["topic"]!.GetValue<string>());
        Assert.True(body["nsfw"]!.GetValue<bool>());
        Assert.Equal(5, body["rate_limit_per_user"]!.GetValue<int>());
        Assert.Equal(2, body["position"]!.GetValue<int>());
        Assert.Empty(ChannelOps.Patch());
    }

    [Fact]
    public async Task A_channel_patch_with_no_fields_is_refused_before_any_request()
    {
        FakeDiscordHandler discord = new();

        var ex = await Assert.ThrowsAsync<McpException>(() => ChannelOps.PatchAsync(discord.CreateClient(), new(GuildId), new(ChannelId), null, new JsonObject(), null, null, CancellationToken.None));

        Assert.Contains("Nothing to change", ex.Message, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_missing_stage_is_nothing_and_the_wrong_kind_of_channel_is_refused()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        var rest = discord.CreateClient();
        var text = await ChannelDescriptions.GetInGuildAsync(rest, new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Null(await ChannelOps.FindStageAsync(rest, new(ChannelId), CancellationToken.None));
        var stage = await Assert.ThrowsAsync<McpException>(() => ChannelOps.RequireStageChannelAsync(rest, new(GuildId), new(ChannelId), CancellationToken.None));
        var thread = await Assert.ThrowsAsync<McpException>(() => ChannelOps.RequireThreadAsync(rest, new(GuildId), new(ChannelId), CancellationToken.None));
        var voice = await Assert.ThrowsAsync<McpException>(() => ChannelOps.SetVoiceStatusAsync(rest, text, "s", null, CancellationToken.None));

        Assert.EndsWith("is not a stage channel.", stage.Message, StringComparison.Ordinal);
        Assert.EndsWith("is not a thread.", thread.Message, StringComparison.Ordinal);
        Assert.Contains("has no status line", voice.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pinning_a_post_keeps_its_other_flags_and_tags_need_a_forum()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ThreadJson(ChannelId, 1, "post", flags: 16))
            .On(HttpMethod.Get, "/channels/1", FakeDiscordHandler.ChannelJson(1, 0, GuildId, "text"));
        var rest = discord.CreateClient();
        var thread = (NetCord.GuildThread)await ChannelDescriptions.GetInGuildAsync(rest, new(GuildId), new(ChannelId), CancellationToken.None);
        JsonObject body = [];

        await ChannelOps.ApplyPostFieldsAsync(rest, body, thread, pinned: true, tags: null, CancellationToken.None);
        var ex = await Assert.ThrowsAsync<McpException>(() => ChannelOps.ApplyPostFieldsAsync(rest, body, thread, null, [5], CancellationToken.None));

        Assert.Equal(18, body["flags"]!.GetValue<int>());
        Assert.Contains("is not a forum post", ex.Message, StringComparison.Ordinal);
    }
}
