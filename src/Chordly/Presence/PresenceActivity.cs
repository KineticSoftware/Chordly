using System.Diagnostics;
using ModelContextProtocol.Server;

namespace Chordly.Presence;

/// <summary>
/// Counts the tool calls in flight by kind so the bot's status can follow what it is doing. The most serious kind wins when
/// several overlap (destructive over write over read), and the status lingers for twenty seconds after the last call ends so a
/// quick call is still seen before the bot goes back to idle.
/// </summary>
internal sealed class PresenceActivity
{
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(20);

    private readonly object _gate = new();
    private int _read;
    private int _write;
    private int _destructive;
    private long _lastEnd;
    private ActivityKind _last = ActivityKind.Idle;

    /// <summary>Notes that a tool call of this kind has started.</summary>
    /// <param name="kind">The kind of the call.</param>
    public void Begin(ActivityKind kind)
    {
        lock (_gate)
        {
            Count(kind, +1);
        }
    }

    /// <summary>Notes that a tool call of this kind has finished.</summary>
    /// <param name="kind">The kind of the call.</param>
    public void End(ActivityKind kind)
    {
        lock (_gate)
        {
            Count(kind, -1);
            _lastEnd = Stopwatch.GetTimestamp();
            _last = kind;
        }
    }

    /// <summary>What the status should show at timestamp <paramref name="now"/> (from <see cref="Stopwatch.GetTimestamp"/>).</summary>
    /// <param name="now">The current time as a <see cref="Stopwatch.GetTimestamp"/> value.</param>
    /// <returns>The kind of the most important call in progress, or the last one for a short while after it, or idle.</returns>
    public ActivityKind Current(long now)
    {
        lock (_gate)
        {
            if (_destructive > 0)
            {
                return ActivityKind.Destructive;
            }

            if (_write > 0)
            {
                return ActivityKind.Write;
            }

            if (_read > 0)
            {
                return ActivityKind.Read;
            }

            return _last != ActivityKind.Idle && Stopwatch.GetElapsedTime(_lastEnd, now) < Linger ? _last : ActivityKind.Idle;
        }
    }

    /// <summary>Adds to or takes from the number of calls in progress of a kind.</summary>
    /// <param name="kind">The kind of the call.</param>
    /// <param name="delta">+1 when a call starts, -1 when it ends.</param>
    private void Count(ActivityKind kind, int delta)
    {
        switch (kind)
        {
            case ActivityKind.Read:
                _read = Math.Max(0, _read + delta);
                break;
            case ActivityKind.Destructive:
                _destructive = Math.Max(0, _destructive + delta);
                break;
            default:
                _write = Math.Max(0, _write + delta);
                break;
        }
    }
}

internal static class PresenceActivityFilter
{
    /// <summary>Tells <see cref="PresenceActivity"/> when a tool call starts and ends.</summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder WithDiscordPresenceActivity(this IMcpServerBuilder builder)
        => builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
        {
            if (context.Services?.GetService(typeof(PresenceActivity)) is not PresenceActivity activity)
            {
                return await next(context, cancellationToken);
            }

            var kind = PresenceMood.KindOf((context.MatchedPrimitive as McpServerTool)?.ProtocolTool.Annotations);
            activity.Begin(kind);
            try
            {
                return await next(context, cancellationToken);
            }
            finally
            {
                activity.End(kind);
            }
        }));
}
