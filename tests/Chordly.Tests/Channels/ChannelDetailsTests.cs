using System.Net;
using Chordly.Channels;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>What get_channel adds to a channel's own description.</summary>
public class ChannelDetailsTests
{
    [Fact]
    public async Task A_stage_channel_says_whether_a_stage_is_live()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 13, GuildId, "talks"));

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.EndsWith("\nNo live stage.", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(49, "Thread members (49): ")]
    [InlineData(60, "Thread members (50+): ")]
    public async Task A_thread_shows_at_most_fifty_members(int members, string expected)
    {
        var list = string.Join(',', Enumerable.Range(1, members).Select(i => $$"""{"id":"{{ChannelId}}","user_id":"{{i}}","join_timestamp":"2026-12-15T12:00:00+00:00","flags":0}"""));
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ThreadJson(ChannelId, 1, "t"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/thread-members", $"[{list}]");

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Contains(expected + "1, 2, 3", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Members_that_cannot_be_listed_do_not_fail_the_call()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ThreadJson(ChannelId, 1, "t"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/thread-members", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.EndsWith("(Thread members could not be listed.)", text, StringComparison.Ordinal);
    }
}
