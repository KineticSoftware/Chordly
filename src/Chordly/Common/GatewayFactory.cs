using NetCord.Gateway;
using NetCord;

namespace Chordly.Common;

/// <summary>
/// Opens the gateway connection the hosted services use, with no intents. It is its own class so tests can replace it and run the
/// services against a fake gateway instead of Discord.
/// </summary>
internal class GatewayFactory
{
    /// <summary>Creates a gateway client that asks for no intents and shows the given presence.</summary>
    /// <param name="token">The bot token.</param>
    /// <param name="presence">The status to show, or null for none.</param>
    /// <returns>The client, not yet connected.</returns>
    public virtual GatewayClient Create(string token, PresenceProperties? presence)
        => new(new BotToken(token), new GatewayClientConfiguration { Intents = 0, Presence = presence });

    /// <summary>Closes a gateway connection and releases it. A socket that is already gone is not an error while shutting down.</summary>
    /// <param name="gateway">The connection to close.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the connection is closed and disposed.</returns>
    public static async Task CloseAsync(GatewayClient gateway, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.CloseAsync(cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.Net.WebSockets.WebSocketException)
        {
            // Shutting down: nothing useful to do if the socket is already gone.
        }

        gateway.Dispose();
    }
}
