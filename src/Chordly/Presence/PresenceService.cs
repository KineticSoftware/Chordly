using System.Diagnostics.CodeAnalysis;
using Chordly.Common;
using Chordly.Hosting.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord;

namespace Chordly.Presence;

/// <summary>
/// Keeps a gateway connection open, with no intents, only so Discord lists the bot as online (it shows offline to REST-only
/// clients). It runs unless <c>Discord:Presence:Enabled</c> is false; with <c>/botname</c> on, that service carries the
/// presence instead and this one is not added.
/// </summary>
internal sealed class PresenceService(IOptions<ChordlyOptions> options, PresenceProperties presence, PresenceLink link, TextWriter log, GatewayFactory gateways) : IHostedService, IAsyncDisposable
{
    private const int MaxActivityLength = 128;

    private GatewayClient? _gateway;

    /// <summary>Builds the presence for these settings, or says what is wrong with them (whether or not it is switched on).</summary>
    /// <param name="settings">The presence settings.</param>
    /// <param name="presence">Receives the status to show.</param>
    /// <param name="problem">Receives what is wrong with the settings, or empty text.</param>
    /// <returns>True when the settings are valid.</returns>
    public static bool TryBuild(PresenceOptions settings, [NotNullWhen(true)] out PresenceProperties? presence, out string problem)
    {
        presence = null;
        problem = string.Empty;
        UserStatusType? status = settings.Status.Trim().ToLowerInvariant() switch
        {
            "online" or "" => UserStatusType.Online,
            "idle" => UserStatusType.Idle,
            "dnd" or "donotdisturb" or "do-not-disturb" => UserStatusType.DoNotDisturb,
            _ => null,
        };
        if (status is null)
        {
            problem = "CHORDLY_PRESENCE_STATUS must be online, idle or dnd.";
            return false;
        }

        var text = settings.Activity?.Trim();
        if (text is { Length: > MaxActivityLength })
        {
            problem = $"CHORDLY_PRESENCE_ACTIVITY can be at most {MaxActivityLength} characters.";
            return false;
        }

        // With no fixed text the bot starts out idle; the updater changes it as tools run.
        presence = Make(status.Value, string.IsNullOrEmpty(text) ? PresenceMood.Pick(ActivityKind.Idle) : text);
        return true;
    }

    /// <summary>A presence with this status and a custom status line (Discord fixes the activity's name for custom statuses).</summary>
    /// <param name="status">Online, idle, do-not-disturb or invisible.</param>
    /// <param name="text">The custom status text.</param>
    /// <returns>The presence.</returns>
    public static PresenceProperties Make(UserStatusType status, string text)
        => new(status) { Activities = [new UserActivityProperties("Custom Status", UserActivityType.Custom) { State = text }] };

    /// <summary>Whether a fixed status text was configured, which switches off the status that follows what the bot does.</summary>
    /// <param name="settings">The presence settings.</param>
    /// <returns>True when a text was configured.</returns>
    public static bool HasFixedText(PresenceOptions settings) => !string.IsNullOrWhiteSpace(settings.Activity);

    /// <summary>The status type the settings name (online by default), for the updater.</summary>
    /// <param name="settings">The presence settings.</param>
    /// <returns>The status type.</returns>
    public static UserStatusType StatusOf(PresenceOptions settings) => TryBuild(settings, out var presence, out _) ? presence.StatusType : UserStatusType.Online;

    /// <summary>Connects to the gateway so the bot shows as online; a failure is written to the console and the server carries on.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _gateway = gateways.Create(options.Value.RequireToken(), presence);
            await _gateway.StartAsync(cancellationToken: cancellationToken);
            link.Client = _gateway;
            await log.WriteLineAsync("The bot is shown as online (gateway connection, no intents).");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or OperationCanceledException or System.Net.WebSockets.WebSocketException)
        {
            // The MCP tools do not depend on the presence, so a failure is reported and the server carries on.
            await log.WriteLineAsync($"WARNING: the bot could not be shown as online: {ex.Message}");
        }
    }

    /// <summary>Closes the gateway connection, if one was opened.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_gateway is not { } gateway)
        {
            return;
        }

        _gateway = null;
        link.Client = null;
        await GatewayFactory.CloseAsync(gateway, cancellationToken);
    }

    /// <summary>Closes the gateway connection when the service is disposed.</summary>
    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);
}
