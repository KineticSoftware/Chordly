using System.Text.Json;
using Chordly.Common;
using Chordly.Server;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Server;

/// <summary>Counting a server's channels. What each type counts as is tested with get_server, in ServerToolsTests.</summary>
public class ChannelCountsTests
{
    private static string Route => $"/guilds/{GuildId}/channels";

    [Fact]
    public void Channels_are_counted_by_type()
    {
        var channels = JsonElement.Parse("""[{"type":0},{"type":2},{"type":0},{"type":4},{"type":13},{"type":0},{"type":4},{"type":15}]""");

        Assert.Equal(new(Text: 3, Announcement: 0, Forum: 1, Media: 0, Voice: 1, Stage: 1, Categories: 2), ChannelCounts.Read(channels));
        Assert.Equal(default, ChannelCounts.Read(JsonElement.Parse("[]")));
    }

    [Fact]
    public async Task An_answer_without_a_body_is_an_error_and_not_a_server_without_channels()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Route, string.Empty);

        await Assert.ThrowsAsync<JsonException>(() => ChannelCounts.GetAsync(new NetCordReads(discord.CreateClient()), new(GuildId), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_count_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = new FakeDiscordHandler { Override = _ => FakeDiscordHandler.LimitUsedUp() };
        using var rest = discord.CreateClient();
        await rest.GetGuildChannelsAsync(GuildId, cancellationToken: cancel.Token);

        var count = ChannelCounts.GetAsync(new NetCordReads(rest), new(GuildId), cancel.Token);

        // The fake answers at once, so a count that is not held back has already sent its request, and the limit lasts an hour.
        Assert.False(count.IsCompleted);
        Assert.Single(discord.Requests);
        await cancel.CancelAsync();

        // Bounded, so a request that does not listen to the token fails here instead of waiting out the hour.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => count.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }
}
