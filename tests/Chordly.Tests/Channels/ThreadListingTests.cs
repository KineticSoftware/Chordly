using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Which threads list_threads reads, and how they are written.</summary>
public class ThreadListingTests
{
    [Theory]
    [InlineData(null, "active")]
    [InlineData(" Archived ", "archived")]
    [InlineData("private", "private")]
    public void The_status_word_is_read_and_defaults_to_active(string? given, string expected)
        => Assert.Equal(expected, ThreadListing.ParseStatus(given, new(ChannelId)));

    [Fact]
    public void An_unknown_status_or_an_archive_without_a_channel_is_refused()
    {
        Assert.Throws<McpException>(() => ThreadListing.ParseStatus("old", new(ChannelId)));
        Assert.StartsWith("channelId is required", Assert.Throws<McpException>(() => ThreadListing.ParseStatus("private", null)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_whole_server_is_listed_with_channel_names_and_tags()
    {
        var thread = FakeDiscordHandler.ThreadJson(2, ChannelId, "Plans").TrimEnd()[..^1] + ",\"applied_tags\":[\"3\",\"4\"]}";
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/threads/active", $$"""{"threads":[{{thread}}],"members":[]}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general")}]");

        var listing = await ThreadListing.ReadAsync(discord.CreateClient(), new(GuildId), null, "active", CancellationToken.None);

        Assert.Equal(
            $"Retrieved 1 active threads in the server:\n- **Plans** (ID: 2)\n  • Archived: False\n  • Locked: False\n  • Created: 2026-12-14 12:00:00Z\n  • Messages: 3\n  • Tags: 3, 4\n  • Jump URL: https://discord.com/channels/{GuildId}/2\n  • Channel: #general",
            ThreadText.List(listing, "active", new(GuildId)));
    }

    [Fact]
    public void Nothing_found_names_where_it_looked()
        => Assert.Equal("No archived threads found in #general.", ThreadText.List(new ThreadListing("#general", new List<GuildThread>(), []), "archived", new(GuildId)));
}
