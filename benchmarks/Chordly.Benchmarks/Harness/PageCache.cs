using System.Collections.Concurrent;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// The pages of a long list. A page is built when it is first asked for and is the same array from then on, so pages that no
/// scenario reads cost nothing, and a call that is measured finds its pages ready.
/// </summary>
/// <param name="total">How many items the whole list has.</param>
/// <param name="build">Makes the page that starts at an item and holds a number of them.</param>
internal sealed class PageCache(int total, Func<int, int, byte[]> build)
{
    private readonly ConcurrentDictionary<(int Start, int Count), byte[]> _pages = new();

    /// <summary>One page, shorter at the end of the list and empty after it.</summary>
    /// <param name="start">The number of the first item.</param>
    /// <param name="limit">How many items to give at most.</param>
    /// <returns>The page's bytes.</returns>
    public byte[] Get(int start, int limit)
    {
        var from = Math.Clamp(start, 0, total);
        return _pages.GetOrAdd((from, Math.Min(limit, total - from)), static (page, make) => make(page.Start, page.Count), build);
    }
}
