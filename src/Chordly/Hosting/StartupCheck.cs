using System.Net.Http;
using NetCord.Rest;

namespace Chordly.Hosting;

/// <summary>
/// Verifies the bot token once at startup (<c>GET /users/@me</c>) and explains failures on stderr,
/// which MCP clients capture, since stdout is reserved for the protocol.
/// </summary>
internal sealed class StartupCheck(RestClient rest, TextWriter stderr)
{
    /// <summary>Asks Discord who the token belongs to, so a wrong token is reported at start-up with a fix instead of on the first tool call.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when the token works or the check could not be made; false when Discord rejected the token.</returns>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            var me = await rest.GetCurrentUserAsync(cancellationToken: cancellationToken);
            await stderr.WriteLineAsync($"chordly: connected to Discord as bot '{me.Username}' ({me.Id}).");
            return true;
        }
        catch (RestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            await stderr.WriteLineAsync(
                "ERROR: Discord rejected CHORDLY_DISCORD_TOKEN (invalid, reset or revoked).\n" +
                "  Fix: create a fresh token in the Discord Developer Portal (Bot -> Reset Token) and set it\n" +
                "       WITHOUT surrounding quotes. The MCP server cannot start.");
            return false;
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or TaskCanceledException)
        {
            await stderr.WriteLineAsync(
                $"ERROR: Could not reach Discord to verify the bot token: {ex.Message}\n" +
                "  Check the network connection and try again. The MCP server cannot start.");
            return false;
        }
    }
}
