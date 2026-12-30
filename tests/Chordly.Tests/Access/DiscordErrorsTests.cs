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

    [Fact]
    public async Task A_50001_also_names_the_permissions_that_only_some_options_need()
    {
        // Real Discord answers 50001 when the bot may not edit a thread, which takes Manage Threads and not Manage Channels.
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden)
            .On(HttpMethod.Delete, $"/channels/{ChannelId}", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "delete_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("this tool needs: Manage Channels, View Channels (also Manage Threads in some cases). See docs/PERMISSIONS.md.", text, StringComparison.Ordinal);
    }
}
