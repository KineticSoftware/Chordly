using System.Net;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Access;

/// <summary>What a tool answers when Discord refuses a request.</summary>
public class DiscordErrorsTests
{
    [Fact]
    public async Task A_50001_does_not_assume_the_refusal_is_about_a_channel()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("Discord API error 403: Missing Access (Discord error 50001).", text, StringComparison.Ordinal);
        Assert.Contains(
            "Discord refused access. If this is about a channel, check that the bot can view it. Otherwise check that the bot is in the server; " +
            "the server may also lack the feature this needs.",
            text,
            StringComparison.Ordinal);
    }
}
