namespace Chordly.Tests.Support;

/// <summary>
/// Measures what an action allocates on the calling thread, for the allocation budgets (R-071, R-421). Budgets are set a little
/// above what the code allocates today, so an accidental regression (a Split, a LINQ chain, a per-call dictionary) fails.
/// <para>
/// Every figure is the lowest of several rounds. A regression allocates in every round; a one-off cost does not. Such a cost is a
/// late tier-up, a lazily built table, or the counter itself: when a background GC finishes marking, the runtime takes back the
/// thread's allocation buffer and still counts the unused part, up to about 8 KB, as allocated by the thread.
/// </para>
/// </summary>
internal static class AllocationMeter
{
    private const int Rounds = 5;

    /// <summary>Bytes a call, after one warm-up call: for work whose cost is the text it builds.</summary>
    public static long PerCall(Action action, int calls = 200) => CheapestRound(action, calls, warmUp: 1) / calls;

    /// <summary>
    /// Bytes a call, after a warm-up long enough for the JIT's tier-up and for lazy tables and caches: for work done on every
    /// tool call, which is expected to cost little or nothing.
    /// </summary>
    public static long PerHotCall(Action action, int calls = 1000) => CheapestRound(action, calls, warmUp: 100) / calls;

    /// <summary>Bytes of a whole round of calls, for a caller that takes one measurement from another before dividing.</summary>
    public static long CheapestRound(Action action, int calls, int warmUp)
    {
        for (var i = 0; i < warmUp; i++)
        {
            action();
        }

        var lowest = long.MaxValue;
        for (var round = 0; round < Rounds; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < calls; i++)
            {
                action();
            }

            lowest = Math.Min(lowest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return lowest;
    }
}
