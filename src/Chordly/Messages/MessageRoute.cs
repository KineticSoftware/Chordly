using Chordly.Common;
using Chordly.Webhooks;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>
/// Where a message operation goes: a channel (which includes threads and DM channels), the DM with a user, or, for editing and
/// deleting, a webhook's own message. Exactly one must be given. Parsing is synchronous so a bad argument fails before any call.
/// </summary>
internal readonly record struct MessageRoute(ChannelId? Channel, UserId? User, (WebhookId Id, string Token)? Webhook)
{
    /// <summary>Works out where a message goes from the parameters a tool was given: a channel, a user's direct messages or (when allowed) a webhook; exactly one must be given.</summary>
    /// <param name="channelId">ID of a channel, thread or direct-message channel, or null.</param>
    /// <param name="userId">ID of a user to send direct messages to, or null.</param>
    /// <param name="webhookUrl">A webhook address, or null.</param>
    /// <param name="allowWebhook">Whether a webhook is an allowed destination for this tool.</param>
    /// <returns>The destination.</returns>
    public static MessageRoute Parse(string? channelId, string? userId, string? webhookUrl = null, bool allowWebhook = false)
    {
        var channel = ChannelId.Optional(channelId, nameof(channelId));
        var user = UserId.Optional(userId, nameof(userId));
        var hasWebhook = !string.IsNullOrWhiteSpace(webhookUrl);
        if (hasWebhook && !allowWebhook)
        {
            throw new McpException("webhookUrl is not accepted by this tool.");
        }

        var given = (channel is null ? 0 : 1) + (user is null ? 0 : 1) + (hasWebhook ? 1 : 0);
        if (given != 1)
        {
            throw new McpException(allowWebhook
                ? "Give exactly one of channelId (a channel, thread or DM channel), userId (the direct-message channel with that user) or webhookUrl (a message sent by a webhook)."
                : "Give exactly one of channelId (a channel, thread or DM channel) or userId (the direct-message channel with that user).");
        }

        return new MessageRoute(channel, user, hasWebhook ? WebhookUrl.Parse(webhookUrl) : null);
    }

    /// <summary>The thread a webhook message is in. Only a webhook message needs one; a channel or thread ID already says where the message is.</summary>
    /// <param name="threadId">The thread ID the tool was given, or null.</param>
    /// <returns>The thread, or null when none was given.</returns>
    public ChannelId? WebhookThread(string? threadId)
    {
        var thread = ChannelId.Optional(threadId, nameof(threadId));
        return thread is not null && Webhook is null
            ? throw new McpException("threadId only goes with webhookUrl. For a channel or a direct message, give the thread's own ID as channelId.")
            : thread;
    }

    /// <summary>The channel ID, opening the direct-message channel first when a user was given. Not valid for a webhook route.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The channel ID, opening the direct-message channel with the user first when needed.</returns>
    public async Task<ChannelId> ChannelAsync(RestClient rest, CancellationToken cancellationToken)
        => Channel ?? new ChannelId((await rest.GetDMChannelAsync(User?.Value ?? throw new InvalidOperationException("A webhook destination has no channel."), cancellationToken: cancellationToken)).Id);
}
