using System.Globalization;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>One message in full, as <c>read_messages</c> shows it: its text, attachments, whole embeds and the message it replies to.</summary>
internal static class MessageDetails
{
    /// <summary>Reads one message, through the webhook when the destination is one.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">Where the message is.</param>
    /// <param name="message">ID of the message.</param>
    /// <param name="thread">The thread a webhook message is in, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The message, and the ID of its channel, or 0 for a webhook message.</returns>
    public static async Task<(RestMessage Message, ChannelId Channel)> FetchAsync(
        RestClient rest, MessageRoute route, MessageId message, ChannelId? thread, CancellationToken cancellationToken)
    {
        if (route.Webhook is { } hook)
        {
            return (await rest.GetWebhookMessageAsync(hook.Id.Value, hook.Token, message.Value, thread?.Value, cancellationToken: cancellationToken), default);
        }

        var channel = await route.ChannelAsync(rest, cancellationToken);
        return (await rest.GetMessageAsync(channel.Value, message.Value, cancellationToken: cancellationToken), channel);
    }

    /// <summary>The message as text. The message it replies to is looked up when Discord did not send it along.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="message">The message.</param>
    /// <param name="channel">ID of its channel, or 0 when there is nowhere to look.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    public static async Task<string> DescribeAsync(RestClient rest, RestMessage message, ChannelId channel, CancellationToken cancellationToken)
    {
        var text = WithAttachments(message);
        if (message.Type != MessageType.Reply || message.MessageReference?.MessageId is not { } referencedId)
        {
            return text;
        }

        var referenced = message.ReferencedMessage;
        if (referenced is null && channel != default)
        {
            try
            {
                referenced = await rest.GetMessageAsync(channel.Value, referencedId, cancellationToken: cancellationToken);
            }
            catch (RestException)
            {
                // The original may have been deleted; the reply is still worth returning.
            }
        }

        return referenced is null
            ? $"{text}\n**Replying to:** message {referencedId.ToString(CultureInfo.InvariantCulture)} (deleted or not available)"
            : $"{text}\n**Replying to:**\n{MessageFormatter.Format(referenced)}";
    }

    /// <summary>The message as text, followed by its attachments when it has any.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The text.</returns>
    private static string WithAttachments(RestMessage message)
    {
        var text = MessageFormatter.Format(message, full: true);
        if (message.Attachments.Count == 0)
        {
            return text;
        }

        var sb = StringBuilders.Rent();
        sb.Append(text).Append("\n**Attachments:**");
        foreach (var attachment in message.Attachments)
        {
            sb.Append("\n- (Attachment ID: ").Append(attachment.Id).Append(") `").Append(MessageFormatter.Name(attachment.FileName)).Append("` (");
            MessageFormatter.AppendSize(sb, attachment.Size);
            sb.Append(", ").Append(attachment.ContentType ?? "unknown").Append(")\n  URL: ").Append(attachment.Url).Append("\n  Proxy URL: ").Append(attachment.ProxyUrl);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }
}
