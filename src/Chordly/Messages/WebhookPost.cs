using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>A message to be posted through a webhook. It is here, not with the webhooks, because it is made of message parts.</summary>
internal static class WebhookPost
{
    private const int MaxUsernameLength = 80;

    /// <summary>Checks the arguments of a webhook message and puts them together. Only users can be pinged.</summary>
    /// <param name="message">The text, or null.</param>
    /// <param name="embed">An embed, or null.</param>
    /// <param name="poll">A poll, or null.</param>
    /// <param name="username">A name for this message, or null.</param>
    /// <param name="avatarUrl">A picture for this message, or null.</param>
    /// <param name="suppressEmbeds">Whether to leave out link previews.</param>
    /// <param name="silent">Whether to send without notifying.</param>
    /// <param name="thread">The existing thread to post into, or null.</param>
    /// <param name="threadName">The title of a new forum post, or null.</param>
    /// <param name="tags">Tags of the new forum post.</param>
    /// <returns>The message.</returns>
    public static WebhookMessageProperties Read(
        string? message, EmbedInput? embed, PollInput? poll, string? username, string? avatarUrl, bool? suppressEmbeds, bool? silent, ChannelId? thread, string? threadName, ulong[] tags)
    {
        if (string.IsNullOrWhiteSpace(message) && embed is null && poll is null)
        {
            throw new McpException("Give message, an embed or a poll.");
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            ToolArguments.RequireMessageLength(message, nameof(message));
        }

        if (username is { Length: > MaxUsernameLength })
        {
            throw new McpException($"username is {username.Length} characters; Discord allows at most 80.");
        }

        if (thread is not null && !string.IsNullOrWhiteSpace(threadName))
        {
            throw new McpException("Give threadId (post into a thread) or threadName (start a forum post), not both.");
        }

        if (tags.Length > 0 && string.IsNullOrWhiteSpace(threadName))
        {
            throw new McpException("appliedTagIds only goes with threadName, because tags belong to a new forum post.");
        }

        return new WebhookMessageProperties
        {
            Content = string.IsNullOrWhiteSpace(message) ? null : message,
            Username = string.IsNullOrWhiteSpace(username) ? null : username.Trim(),
            AvatarUrl = EmbedInput.HttpsOrNull(avatarUrl, nameof(avatarUrl)),
            Embeds = embed is null ? null : [embed.ToProperties()],
            Poll = poll?.ToProperties(),
            Flags = SendOptions.Flags(suppressEmbeds, silent),
            ThreadName = string.IsNullOrWhiteSpace(threadName) ? null : threadName.Trim(),
            AppliedTags = tags.Length == 0 ? null : tags,
            AllowedMentions = Mentions.UsersOnly(),
        };
    }
}
