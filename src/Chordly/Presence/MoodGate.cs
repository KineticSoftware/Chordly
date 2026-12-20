using System.Diagnostics;

namespace Chordly.Presence;

/// <summary>
/// Decides when the bot's status may change. Discord allows only a few presence updates in a short time, so two changes are never
/// closer than <see cref="MinimumGap"/>. On top of that a shown mood is kept for the hold time before a different kind replaces it, so an
/// agent that alternates reads and writes does not make the status flicker. A destructive call is the exception: it replaces the status
/// as soon as the minimum gap allows. The first change after start-up is never held.
/// </summary>
internal sealed class MoodGate(TimeSpan hold, long start)
{
    /// <summary>The shortest time between two status updates.</summary>
    public static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(5);

    /// <summary>How long a mood stays unless something destructive happens.</summary>
    public static readonly TimeSpan DefaultHold = TimeSpan.FromSeconds(30);

    private long _sentAt = start;
    private bool _changed;

    /// <summary>The kind whose status is currently shown.</summary>
    public ActivityKind Shown { get; private set; } = ActivityKind.Idle;

    /// <summary>True when <paramref name="wanted"/> may replace the shown status at timestamp <paramref name="now"/>.</summary>
    /// <param name="wanted">The kind of status that is wanted.</param>
    /// <param name="now">The current time as a <see cref="Stopwatch.GetTimestamp"/> value.</param>
    /// <returns>True when the status may change now.</returns>
    public bool MaySend(ActivityKind wanted, long now)
    {
        if (wanted == Shown)
        {
            return false;
        }

        var since = Stopwatch.GetElapsedTime(_sentAt, now);
        return since >= MinimumGap && (wanted == ActivityKind.Destructive || !_changed || since >= hold);
    }

    /// <summary>Records that the status for <paramref name="kind"/> was sent at timestamp <paramref name="now"/>.</summary>
    /// <param name="kind">The kind whose status was sent.</param>
    /// <param name="now">The time it was sent, as a <see cref="Stopwatch.GetTimestamp"/> value.</param>
    public void Sent(ActivityKind kind, long now)
    {
        Shown = kind;
        _sentAt = now;
        _changed = true;
    }
}
