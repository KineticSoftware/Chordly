using System.Net;
using Chordly.Emojis;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Emojis;

/// <summary>Creating, editing and deleting emojis and stickers.</summary>
public class ExpressionStoreTests
{
    [Theory]
    [InlineData(true, "/applications/9/emojis/5")]
    [InlineData(false, "/guilds/9/emojis/5")]
    public async Task An_emoji_is_read_before_it_is_deleted_from_its_owner(bool application, string route)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, route, FakeDiscordHandler.EmojiJson(5, "bolt"))
            .On(HttpMethod.Delete, route, string.Empty, HttpStatusCode.NoContent);

        var removed = await ExpressionStore.DeleteEmojiAsync(discord.CreateClient(), application, 9, new(5), "old", TestContext.Current.CancellationToken);

        Assert.Equal("bolt", removed.Name);
        Assert.Equal([HttpMethod.Get, HttpMethod.Delete], discord.Requests.Select(r => r.Method));
    }

    [Fact]
    public async Task An_emoji_open_to_everyone_is_created_without_a_role_list()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/emojis", FakeDiscordHandler.EmojiJson(5, "bolt"));
        var picture = new NetCord.Rest.ImageProperties(NetCord.ImageFormat.Png, new byte[] { 1 });

        await ExpressionStore.CreateEmojiAsync(discord.CreateClient(), false, GuildId, "bolt", picture, [], null, TestContext.Current.CancellationToken);

        Assert.Contains("\"roles\":null", Assert.Single(discord.Requests).Body, StringComparison.Ordinal);
    }
}
