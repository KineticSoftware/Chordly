using Chordly.Common;
using Chordly.Webhooks;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>
/// Where a message operation goes: a channel (which includes threads and DM channels), the DM with a user, or, for editing and
/// deleting, a webhook's own message. Exactly one must be given. Parsing is synchronous so a bad argument fails before any call.
/// </summary>
internal readonly record struct MessageRoute(ulong? Channel, ulong? User, (ulong Id, string Token)? Webhook)
{
    /// <summary>Works out where a message goes from the parameters a tool was given: a channel, a user's direct messages or (when allowed) a webhook; exactly one must be given.</summary>
    /// <param name="channelId">ID of a channel, thread or direct-message channel, or null.</param>
    /// <param name="userId">ID of a user to send direct messages to, or null.</param>
    /// <param name="webhookUrl">A webhook address, or null.</param>
    /// <param name="allowWebhook">Whether a webhook is an allowed destination for this tool.</param>
    /// <returns>The destination.</returns>
    public static MessageRoute Parse(string? channelId, string? userId, string? webhookUrl = null, bool allowWebhook = false)
    {
        var channel = SnowflakeParser.Optional(channelId, nameof(channelId));
        var user = SnowflakeParser.Optional(userId, nameof(userId));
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

    /// <summary>The channel ID, opening the direct-message channel first when a user was given. Not valid for a webhook route.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The channel ID, opening the direct-message channel with the user first when needed.</returns>
    public async Task<ulong> ChannelAsync(RestClient rest, CancellationToken cancellationToken)
        => Channel ?? (await rest.GetDMChannelAsync(User!.Value, cancellationToken: cancellationToken)).Id;
}
