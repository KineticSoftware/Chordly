using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Webhooks;

/// <summary>Finding a webhook of a server.</summary>
internal static class WebhookLookup
{
    /// <summary>Fetches a webhook and checks it belongs to the server.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="id">ID of the webhook.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The webhook.</returns>
    public static async Task<Webhook> FindAsync(RestClient rest, GuildId guild, WebhookId id, CancellationToken cancellationToken)
    {
        var found = await rest.GetWebhookAsync(id.Value, cancellationToken: cancellationToken);
        return found.GuildId is { } owner && owner != guild.Value ? throw new McpException($"Webhook {id} was not found in server {guild}.") : found;
    }
}
