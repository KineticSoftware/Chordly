using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>A change to a message, as <c>edit_message</c> was given it.</summary>
/// <param name="Message">ID of the message.</param>
/// <param name="Thread">The thread a webhook message is in, or null.</param>
/// <param name="Content">The new text, or null to keep it.</param>
/// <param name="Embeds">The embeds to replace the message's with, or null to keep them.</param>
/// <param name="SuppressEmbeds">Whether link previews are hidden, or null to keep that.</param>
internal sealed record MessageEdit(MessageId Message, ChannelId? Thread, string? Content, EmbedProperties[]? Embeds, bool? SuppressEmbeds)
{
    /// <summary>Checks the arguments of an edit.</summary>
    /// <param name="route">Where the message is.</param>
    /// <param name="messageId">The message ID.</param>
    /// <param name="content">The new text, or null.</param>
    /// <param name="embed">A replacement embed, or null.</param>
    /// <param name="suppressEmbeds">Whether to hide link previews, or null.</param>
    /// <param name="threadId">The thread a webhook message is in, or null.</param>
    /// <returns>The edit.</returns>
    public static MessageEdit Read(MessageRoute route, string messageId, string? content, EmbedInput? embed, bool? suppressEmbeds, string? threadId)
    {
        var message = MessageId.Require(messageId, nameof(messageId));
        var thread = route.WebhookThread(threadId);
        if (content is null && embed is null && suppressEmbeds is null)
        {
            throw new McpException("Nothing to change: give content, embed or suppressEmbeds.");
        }

        if (content is not null)
        {
            ToolArguments.RequireMessageLength(content, nameof(content));
        }

        return new MessageEdit(message, thread, content, embed is null ? null : [embed.ToProperties()], suppressEmbeds);
    }

    /// <summary>
    /// Sends the edit. Discord replaces all of a message's flags on an edit, so when link previews are changed the flags it has now are
    /// read first and carried over.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">Where the message is.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The edited message.</returns>
    public async Task<RestMessage> SendAsync(RestClient rest, MessageRoute route, CancellationToken cancellationToken)
    {
        if (route.Webhook is { } hook)
        {
            var flags = SuppressEmbeds is { } hide
                ? WithSuppressEmbeds((await rest.GetWebhookMessageAsync(hook.Id.Value, hook.Token, Message.Value, Thread?.Value, cancellationToken: cancellationToken)).Flags, hide)
                : (MessageFlags?)null;
            return await rest.ModifyWebhookMessageAsync(hook.Id.Value, hook.Token, Message.Value, options => Apply(options, flags), Thread?.Value, cancellationToken: cancellationToken);
        }

        var channel = await route.ChannelAsync(rest, cancellationToken);
        var current = SuppressEmbeds is { } hideEmbeds
            ? WithSuppressEmbeds((await rest.GetMessageAsync(channel.Value, Message.Value, cancellationToken: cancellationToken)).Flags, hideEmbeds)
            : (MessageFlags?)null;
        return await rest.ModifyMessageAsync(channel.Value, Message.Value, options => Apply(options, current), cancellationToken: cancellationToken);
    }

    /// <summary>Turns the link-preview flag of a message on or off and leaves its other flags alone.</summary>
    /// <param name="current">The message's flags now.</param>
    /// <param name="suppress">true to hide the embeds, false to show them.</param>
    /// <returns>The flags to send.</returns>
    private static MessageFlags WithSuppressEmbeds(MessageFlags current, bool suppress)
        => suppress ? current | MessageFlags.SuppressEmbeds : current & ~MessageFlags.SuppressEmbeds;

    /// <summary>Writes the change into NetCord's options.</summary>
    /// <param name="options">The options of the request.</param>
    /// <param name="flags">The flags to set, or null to leave them.</param>
    private void Apply(MessageOptions options, MessageFlags? flags)
    {
        options.Content = Content;
        options.Embeds = Embeds;
        options.Flags = flags;
        options.AllowedMentions = Mentions.UsersOnly();
    }
}
