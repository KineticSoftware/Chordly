using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetCord.Gateway;
using NetCord;

namespace Chordly.Presence;

/// <summary>The gateway connection that carries the presence, shared by the service that owns it and the updater that changes the status.</summary>
internal sealed class PresenceLink
{
    public volatile GatewayClient? Client;
}

/// <summary>
/// Changes the bot's custom status to match what it is doing (idle, reading, writing, or handling something destructive). Discord
/// allows only a few presence updates in a short time, so changes are checked every second and <see cref="MoodGate"/> decides when one
/// may be sent: never closer than five seconds, and a shown mood is held for the hold time unless something destructive happens.
/// The clock is a parameter only so tests can move time by hand; it must count in <see cref="System.Diagnostics.Stopwatch.Frequency"/> units, as the system clock does.
/// </summary>
internal sealed partial class PresenceUpdater(PresenceActivity activity, PresenceLink link, UserStatusType status, TimeSpan hold, ILogger<PresenceUpdater> logger, TimeProvider? time = null) : BackgroundService
{
    /// <summary>Once a second, compares what the bot is doing with the status shown and changes the status when the mood gate allows it.</summary>
    /// <param name="stoppingToken">Cancelled when the server stops.</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var clock = time ?? TimeProvider.System;
        var gate = new MoodGate(hold, clock.GetTimestamp());
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(1), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var now = clock.GetTimestamp();
                var wanted = activity.Current(now);
                if (link.Client is not { } client || !gate.MaySend(wanted, now))
                {
                    continue;
                }

                var text = PresenceMood.Pick(wanted);
                try
                {
                    await client.UpdatePresenceAsync(PresenceService.Make(status, text), cancellationToken: stoppingToken);
                    gate.Sent(wanted, now);
                    var name = wanted.ToString();
                    Changed(logger, name, text);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.Net.WebSockets.WebSocketException or HttpRequestException)
                {
                    // The connection may be reconnecting; the next tick tries again.
                    Failed(logger, ex.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    [LoggerMessage(EventId = 30, Level = LogLevel.Debug, Message = "Status is now {Kind}: {Text}")]
    private static partial void Changed(ILogger logger, string kind, string text);

    [LoggerMessage(EventId = 31, Level = LogLevel.Debug, Message = "Could not change the status yet: {Reason}")]
    private static partial void Failed(ILogger logger, string reason);
}
