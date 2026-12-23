using System.Text.Json.Nodes;
using Chordly.Emojis;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Emojis;

/// <summary>How emojis, stickers and sounds are written.</summary>
public class ExpressionTextTests
{
    [Fact]
    public async Task A_server_emoji_says_who_may_use_it_and_how()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/emojis/5", FakeDiscordHandler.EmojiJson(5, "spin", animated: true, roles: "[\"1\",\"2\"]"))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/emojis/6", FakeDiscordHandler.EmojiJson(6, "bolt"));
        var rest = discord.CreateClient();

        var limited = ExpressionText.Emoji(await rest.GetGuildEmojiAsync(GuildId, 5, cancellationToken: TestContext.Current.CancellationToken));
        var open = ExpressionText.Emoji(await rest.GetGuildEmojiAsync(GuildId, 6, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("Emoji: **spin** (ID: 5)\nAnimated: True\nUsable by roles: 1, 2\nUsage: <a:spin:5>", limited);
        Assert.Equal("Emoji: **bolt** (ID: 6)\nAnimated: False\nUsable by roles: everyone\nUsage: <:bolt:6>", open);
    }

    [Fact]
    public void A_sound_line_shows_only_what_the_sound_has()
    {
        var full = JsonNode.Parse("""{"name":"boo","sound_id":"5","volume":0.5,"emoji_id":"7","available":false,"user":{"username":"dana"}}""");

        Assert.Equal("- boo (ID: 5) | volume 0.5 | emoji 7 | not available (needs more server boosts) | by dana", ExpressionText.Sound(full));
        Assert.Equal("- x (ID: 6) | volume 1", ExpressionText.Sound(JsonNode.Parse("""{"name":"x","sound_id":"6","volume":1}""")));
    }

    [Fact]
    public void Nothing_to_list_says_so()
    {
        Assert.Equal("No sticker packs found.", ExpressionText.Packs([]));
        Assert.Equal("No custom stickers found on this server.", ExpressionText.Stickers([]));
    }
}
