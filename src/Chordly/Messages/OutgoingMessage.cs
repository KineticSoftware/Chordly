using System.Globalization;
using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>A message being sent: what <c>send_message</c> was given, and what it answers.</summary>
internal static class OutgoingMessage
{
    private const int MaxStickers = 3;

    /// <summary>Checks the parts of a message and builds it. Only users can be mentioned.</summary>
    /// <param name="replyToMessageId">The message replied to, or null.</param>
    /// <param name="content">The text, or null.</param>
    /// <param name="embed">An embed, or null.</param>
    /// <param name="poll">A poll, or null.</param>
    /// <param name="stickerIds">Comma-separated sticker IDs, or null.</param>
    /// <param name="suppressEmbeds">true to hide link previews.</param>
    /// <param name="silent">true to send without notifying anyone.</param>
    /// <returns>The message to send.</returns>
    public static MessageProperties Build(
        string? replyToMessageId, string? content, EmbedInput? embed, PollInput? poll, string? stickerIds, bool? suppressEmbeds, bool? silent)
    {
        var reply = MessageId.Optional(replyToMessageId, nameof(replyToMessageId));
        var stickers = ToolArguments.Ids(stickerIds, nameof(stickerIds));
        if (stickers.Length > MaxStickers)
        {
            throw new McpException($"A message can carry at most {MaxStickers} stickers.");
        }

        if (string.IsNullOrWhiteSpace(content) && embed is null && poll is null && stickers.Length == 0)
        {
            throw new McpException("Give content, an embed, a poll or a sticker.");
        }

        if (!string.IsNullOrWhiteSpace(content))
        {
            ToolArguments.RequireMessageLength(content, nameof(content));
        }

        return new MessageProperties
        {
            Content = string.IsNullOrWhiteSpace(content) ? null : content,
            AllowedMentions = Mentions.UsersOnly(),
            Embeds = embed is null ? null : [embed.ToProperties()],
            Poll = poll?.ToProperties(),
            StickerIds = stickers.Length == 0 ? null : stickers,
            Flags = SendOptions.Flags(suppressEmbeds, silent),
            MessageReference = reply is { } replyTo ? MessageReferenceProperties.Reply(replyTo.Value) : null,
        };
    }

    /// <summary>
    /// What to answer once a message is posted. A channel's message needs one more call for its link, because REST messages carry no
    /// server ID; a failure there must not turn the result into an error, or the caller would retry and send it twice.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="user">The user written to directly, or null for a channel.</param>
    /// <param name="channelId">ID of the channel it went to.</param>
    /// <param name="sent">The message Discord returned.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    public static async Task<string> ConfirmAsync(RestClient rest, UserId? user, ChannelId channelId, RestMessage sent, CancellationToken cancellationToken)
    {
        if (user is { } recipient)
        {
            return $"Message sent successfully to user {recipient.ToString(CultureInfo.InvariantCulture)}. Message link: {MessageFormatter.JumpUrl(null, sent)}";
        }

        try
        {
            var found = await rest.GetChannelAsync(channelId.Value, cancellationToken: cancellationToken);
            return $"Message sent successfully. Message link: {MessageFormatter.JumpUrl(found is IGuildChannel inServer ? new GuildId(inServer.GuildId) : null, sent)}";
        }
        catch (RestException)
        {
            return $"Message sent successfully (ID: {sent.Id.ToString(CultureInfo.InvariantCulture)} in channel {channelId.ToString(CultureInfo.InvariantCulture)}; the jump link could not be built).";
        }
    }
}
