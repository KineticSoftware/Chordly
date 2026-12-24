using System.Globalization;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Webhooks;

/// <summary>How webhooks are written for the model. A token is only ever shown for a webhook just created.</summary>
internal static class WebhookText
{
    /// <summary>Lists webhooks, one line each, with their tokens hidden.</summary>
    /// <param name="webhooks">The webhooks.</param>
    /// <returns>The text.</returns>
    public static string List(IReadOnlyList<Webhook> webhooks)
    {
        if (webhooks.Count == 0)
        {
            return "No webhooks found";
        }

        var sb = StringBuilders.Rent();
        sb.Append("**Retrieved ").Append(webhooks.Count).Append(" webhooks:**");
        for (var i = 0; i < webhooks.Count; i++)
        {
            var webhook = webhooks[i];
            sb.Append("\n- (ID: ").Append(webhook.Id).Append(") **[").Append(webhook.Name).Append("]** ");
            WebhookUrl.AppendMasked(sb, new WebhookId(webhook.Id));
            if (webhook.ChannelId is { } channel)
            {
                sb.Append(" | Channel: ").Append(channel);
            }
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The answer after a webhook was created, with its full URL.</summary>
    /// <param name="created">The new webhook.</param>
    /// <returns>The text.</returns>
    public static string Created(IncomingWebhook created)
        => string.Create(CultureInfo.InvariantCulture, $"Created {created.Name} webhook (ID: {created.Id}): https://discord.com/api/webhooks/{created.Id}/{created.Token}");

    /// <summary>The answer after a webhook was edited.</summary>
    /// <param name="updated">The webhook as it is now.</param>
    /// <returns>The text.</returns>
    public static string Updated(Webhook updated)
        => string.Create(CultureInfo.InvariantCulture, $"Updated {updated.Name} webhook (ID: {updated.Id}): {WebhookUrl.Masked(new WebhookId(updated.Id))}");

    /// <summary>The answer after a message was posted.</summary>
    /// <param name="sent">The message, or null when Discord did not send it back.</param>
    /// <returns>The text.</returns>
    public static string Sent(RestMessage? sent)
        => sent is null
            ? "Message sent successfully."
            : string.Create(CultureInfo.InvariantCulture, $"Message sent successfully. Message ID: {sent.Id} in channel {sent.ChannelId}");
}
