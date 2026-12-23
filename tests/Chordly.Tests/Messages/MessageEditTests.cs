using System.Text.Json;
using Chordly.Messages;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>The change edit_message sends.</summary>
public class MessageEditTests
{
    private static readonly MessageRoute InChannel = MessageRoute.Parse("333333333333333333", null);

    [Fact]
    public void The_first_bad_argument_is_the_one_reported()
    {
        static string Refusal(string messageId, string? content = null, string? threadId = null)
            => Assert.Throws<McpException>(() => MessageEdit.Read(InChannel, messageId, content, null, null, threadId)).Message;

        Assert.StartsWith("messageId", Refusal("x", threadId: "5"), StringComparison.Ordinal);
        Assert.StartsWith("threadId only goes with webhookUrl", Refusal("1", threadId: "5"), StringComparison.Ordinal);
        Assert.StartsWith("Nothing to change", Refusal("1"), StringComparison.Ordinal);
        Assert.StartsWith("content", Refusal("1", content: " "), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, 4096, 4100)]
    [InlineData(false, 4100, 4096)]
    public async Task Hiding_link_previews_keeps_the_messages_other_flags(bool hide, int before, int expected)
    {
        var message = FakeDiscordHandler.MessageJson(7, ChannelId, "hi", extra: $",\"flags\":{before}");
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", message)
            .On(HttpMethod.Patch, $"/channels/{ChannelId}/messages/7", message);

        await MessageEdit.Read(InChannel, "7", null, null, hide, null).SendAsync(discord.CreateClient(), InChannel, CancellationToken.None);

        var body = JsonElement.Parse(discord.Requests[^1].Body!);
        Assert.Equal(expected, body.GetProperty("flags").GetInt32());
        Assert.False(body.TryGetProperty("content", out _));
    }

    [Fact]
    public async Task New_text_alone_needs_no_look_at_the_message_first()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/channels/{ChannelId}/messages/7", FakeDiscordHandler.MessageJson(7, ChannelId, "new"));

        await MessageEdit.Read(InChannel, "7", "new", null, null, null).SendAsync(discord.CreateClient(), InChannel, CancellationToken.None);

        Assert.Equal(HttpMethod.Patch, Assert.Single(discord.Requests).Method);
    }
}
