using System.Net;
using Chordly.Messages;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>The message send_message builds, and what it answers.</summary>
public class OutgoingMessageTests
{
    [Fact]
    public void Blank_text_is_left_out_and_only_users_can_be_mentioned()
    {
        var message = OutgoingMessage.Build("5", "  ", null, null, "1,2", suppressEmbeds: true, silent: null);

        Assert.Null(message.Content);
        Assert.Equal([1UL, 2UL], message.StickerIds!);
        Assert.Equal(5UL, message.MessageReference!.MessageId);
        Assert.Equal(MessageFlags.SuppressEmbeds, message.Flags);
        Assert.NotNull(message.AllowedMentions);
    }

    [Fact]
    public void The_first_bad_part_is_the_one_reported()
    {
        static string Refusal(string? reply = null, string? content = null, string? stickers = null)
            => Assert.Throws<McpException>(() => OutgoingMessage.Build(reply, content, null, null, stickers, null, null)).Message;

        Assert.StartsWith("replyToMessageId", Refusal(reply: "x", stickers: "1,2,3,4"), StringComparison.Ordinal);
        Assert.Contains("at most 3 stickers", Refusal(stickers: "1,2,3,4"), StringComparison.Ordinal);
        Assert.StartsWith("Give content", Refusal(content: " "), StringComparison.Ordinal);
        Assert.Contains("at most 2000", Refusal(content: new string('a', 2001)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "Message link: https://discord.com/channels/444444444444444444/333333333333333333/7")]
    [InlineData(HttpStatusCode.Forbidden, "Message sent successfully (ID: 7 in channel 333333333333333333; the jump link could not be built).")]
    public async Task A_link_that_cannot_be_built_does_not_fail_the_send(HttpStatusCode status, string expected)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/1", FakeDiscordHandler.MessageJson(7, ChannelId, "hi"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", FakeDiscordHandler.MessageJson(7, ChannelId, "hi"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}", status == HttpStatusCode.OK ? FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "c") : FakeDiscordHandler.Error(50001, "Missing Access"), status);
        var rest = discord.CreateClient();
        var sent = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: CancellationToken.None);

        var text = await OutgoingMessage.ConfirmAsync(new(rest), null, new(ChannelId), sent, CancellationToken.None);

        Assert.Contains(expected, text, StringComparison.Ordinal);
    }
}
