using System.Diagnostics;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ModelContextProtocol;

namespace Chordly.Common;

/// <summary>
/// Progress for long scans. A client that asks for progress sends a progress token with its call; while that call runs, the scans
/// (the members of a role, the audit log, a channel's message history) report how far they are through
/// <see cref="ReportAsync"/>, which sends an MCP progress notification. Without a token nothing is sent. The reporter is kept in an
/// <see cref="AsyncLocal{T}"/> set by <see cref="WithDiscordProgress"/>, so the tools keep their parameters.
/// </summary>
internal static class CallProgress
{
    private const long MinimumGapMilliseconds = 250;

    private static readonly AsyncLocal<Reporter?> Current = new();

    /// <summary>Adds a filter that makes progress reporting available to the tool for the length of one call.</summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder WithDiscordProgress(this IMcpServerBuilder builder)
        => builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
        {
            if (context.Params?.ProgressToken is not { } token)
            {
                return await next(context, cancellationToken);
            }

            Current.Value = new Reporter(context.Server, token);
            try
            {
                return await next(context, cancellationToken);
            }
            finally
            {
                Current.Value = null;
            }
        }));

    /// <summary>
    /// Whether a scan should build and send a progress line now: a client asked for progress and the last notification is old enough.
    /// Ask this before formatting the message, so a call nobody follows (most of them) builds no text. It also stops the scan when
    /// the call has been cancelled, so call it at each page.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when <see cref="ReportAsync"/> will send the notification.</returns>
    public static bool WantsReport(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Current.Value is { } reporter && reporter.IsDue(Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Tells the client how far a scan is. Does nothing when the client sent no progress token, and sends at most one notification a
    /// quarter of a second so a fast scan does not flood the connection. A failure to send is never a failure of the tool.
    /// </summary>
    /// <param name="progress">How much has been done so far; it only goes up.</param>
    /// <param name="total">How much there is at most, or null when that is not known.</param>
    /// <param name="message">A short line for a person, for example "Scanned 3000 members".</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when the notification has been sent or skipped.</returns>
    public static async ValueTask ReportAsync(float progress, float? total, string message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Current.Value is { } reporter)
        {
            await reporter.SendAsync(progress, total, message, cancellationToken);
        }
    }

    private sealed class Reporter(McpServer server, ProgressToken token)
    {
        private long _lastSent;

        /// <summary>Whether enough time has passed since the last notification (or none was sent yet).</summary>
        /// <param name="now">The current <see cref="Stopwatch.GetTimestamp"/> value.</param>
        /// <returns>True when a notification may be sent.</returns>
        public bool IsDue(long now) => _lastSent == 0 || Stopwatch.GetElapsedTime(_lastSent, now).TotalMilliseconds >= MinimumGapMilliseconds;

        /// <summary>Sends one progress notification unless the last one was too recent.</summary>
        /// <param name="progress">How much has been done.</param>
        /// <param name="total">How much there is at most, or null.</param>
        /// <param name="message">The line for a person.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <returns>A task that finishes when the notification has been sent or skipped.</returns>
        public async ValueTask SendAsync(float progress, float? total, string message, CancellationToken cancellationToken)
        {
            var now = Stopwatch.GetTimestamp();
            if (!IsDue(now))
            {
                return;
            }

            _lastSent = now;
            try
            {
                await server.NotifyProgressAsync(token, new ProgressNotificationValue { Progress = progress, Total = total, Message = message }, cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A client that has gone away or does not take notifications must not turn a scan into an error.
            }
        }
    }
}
