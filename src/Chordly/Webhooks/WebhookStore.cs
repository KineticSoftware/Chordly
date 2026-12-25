using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Webhooks;

/// <summary>Creating and editing webhooks. The caller has checked that the channel and the webhook are the server's.</summary>
internal static class WebhookStore
{
    private const int MaxNameLength = 80;

    /// <summary>Checks a name, when one was given.</summary>
    /// <param name="name">The name, or null.</param>
    public static void CheckName(string? name)
    {
        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
            if (name.AsSpan().Trim().Length > MaxNameLength)
            {
                throw new McpException("name must be at most 80 characters.");
            }
        }
    }

    /// <summary>Creates a webhook in a channel.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="name">The name.</param>
    /// <param name="picture">The avatar.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new webhook, with its secret token.</returns>
    public static Task<IncomingWebhook> CreateAsync(RestClient rest, ChannelId channel, string name, Picture picture, string? reason, CancellationToken cancellationToken)
    {
        var properties = new WebhookProperties(name.Trim()) { Avatar = picture.Given && !picture.Image.Data.IsEmpty ? picture.Image : null };
        return rest.CreateWebhookAsync(channel.Value, properties, ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>Edits a webhook. What is null is left as it is.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="id">ID of the webhook.</param>
    /// <param name="name">The new name, or null.</param>
    /// <param name="channel">The channel to move it to, or null.</param>
    /// <param name="picture">The new avatar.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The webhook as it is now.</returns>
    public static Task<Webhook> ModifyAsync(
        RestClient rest, WebhookId id, string? name, ChannelId? channel, Picture picture, string? reason, CancellationToken cancellationToken)
        => rest.ModifyWebhookAsync(
            id.Value,
            options =>
            {
                options.Name = name?.Trim();
                options.ChannelId = channel?.Value;
                options.Avatar = picture.ForNetCord;
            },
            ToolArguments.Reason(reason),
            cancellationToken);
}
