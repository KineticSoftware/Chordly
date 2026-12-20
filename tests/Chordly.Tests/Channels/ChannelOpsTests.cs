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

        var ex = await Assert.ThrowsAsync<McpException>(() => ChannelOps.PatchAsync(discord.CreateClient(), GuildId, ChannelId, null, new JsonObject(), null, null, CancellationToken.None));

        Assert.Contains("Nothing to change", ex.Message, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }
}
