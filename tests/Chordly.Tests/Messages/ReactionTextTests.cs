using System.Text;
using System.Text.Json;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>How reactions are written, from NetCord's objects and from Discord's JSON, which must give the same text.</summary>
public class ReactionTextTests
{
    private static string Reaction(string emoji, int count)
        => $$"""{"emoji":{{emoji}},"count":{{count}},"count_details":{"burst":0,"normal":{{count}}},"burst_colors":[],"me":false,"me_burst":false}""";

    [Fact]
    public async Task Reactions_are_one_line_with_each_emoji_as_the_reaction_tools_take_it()
    {
        var reactions = "[" + string.Join(
            ',',
            Reaction("""{"id":null,"name":"👍"}""", 3),
            Reaction("""{"id":"750000000000000000","name":"party"}""", 12),
            Reaction("""{"id":"750000000000000001","name":null}""", 1),
            Reaction("""{"id":null,"name":"a`\nb"}""", 2)) + "]";
        var json = FakeDiscordHandler.MessageJson(7, ChannelId, "x", extra: $$""","reactions":{{reactions}}""");
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", json);
        using var rest = discord.CreateClient();
        var message = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: TestContext.Current.CancellationToken);
        StringBuilder objects = new();
        StringBuilder read = new();

        ReactionText.Append(objects, message.Reactions);
        ReactionText.AppendJson(read, JsonElement.Parse(json).Field("reactions"u8), new char[json.Length]);

        Assert.Equal("\n  Reactions: 👍 3, party:750000000000000000 12, unknown:750000000000000001 1, a' b 2", read.ToString());
        Assert.Equal(read.ToString(), objects.ToString());
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"reactions":null}""")]
    [InlineData("""{"reactions":[]}""")]
    public void A_message_without_reactions_adds_nothing(string message)
    {
        StringBuilder sb = new();

        ReactionText.AppendJson(sb, JsonElement.Parse(message).Field("reactions"u8), new char[64]);

        Assert.Equal(string.Empty, sb.ToString());
    }
}
