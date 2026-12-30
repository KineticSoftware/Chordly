namespace Chordly.Tests.Live;

/// <summary>
/// What a server process of the live run has written. It is only searched, never printed: it can name the bot and its server, and
/// the log of a run is public.
/// </summary>
internal sealed class LiveLog
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];

    /// <summary>Keeps a line.</summary>
    /// <param name="line">The line.</param>
    public void Add(string line)
    {
        lock (_gate)
        {
            _lines.Add(line);
        }
    }

    /// <summary>The first line that holds a text, or null.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The line, or null.</returns>
    public string? Find(string text)
    {
        lock (_gate)
        {
            return _lines.Find(line => line.Contains(text, StringComparison.Ordinal));
        }
    }

    /// <summary>Waits for a line that holds a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="limit">How long to wait.</param>
    /// <returns>The line, or null when none came in time.</returns>
    public async Task<string?> WaitAsync(string text, TimeSpan limit)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (Find(text) is { } line)
            {
                return line;
            }

            if (watch.Elapsed >= limit)
            {
                return null;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }
}
