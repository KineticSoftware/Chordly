namespace Chordly.Tests.Live;

/// <summary>
/// How long to go on asking for what Discord shows only after a moment. Most things take well under a second and a few take a
/// minute, so the first waits are short and each one is twice as long as the one before, up to the usual wait. All of them together
/// last as long as the given number of usual waits.
/// </summary>
/// <param name="waits">How many of the usual waits to last. With none, nothing is asked twice.</param>
/// <param name="usual">The usual wait. A rehearsal has none, and then asks again as often as there would be waits.</param>
/// <param name="every">The length of every wait, or null to start short and grow to the usual one.</param>
internal sealed class LivePatience(int waits, TimeSpan usual, TimeSpan? every = null)
{
    private TimeSpan _left = waits * usual;
    private TimeSpan _next = every ?? usual / 16;
    private int _waits = waits;

    /// <summary>Waits before the next try.</summary>
    /// <returns>False, without a wait, when there is to be no next try.</returns>
    public async Task<bool> WaitAsync()
    {
        if (Next() is not { } wait)
        {
            return false;
        }

        await Task.Delay(wait, LiveStop.Token);
        return true;
    }

    /// <summary>The next wait, which counts as made.</summary>
    /// <returns>How long it is, or null when there is none left.</returns>
    internal TimeSpan? Next()
    {
        if (usual <= TimeSpan.Zero)
        {
            return _waits-- > 0 ? TimeSpan.Zero : null;
        }

        if (_left <= TimeSpan.Zero)
        {
            return null;
        }

        var wait = _next < _left ? _next : _left;
        _left -= wait;
        _next = every ?? (_next * 2 < usual ? _next * 2 : usual);
        return wait;
    }
}
