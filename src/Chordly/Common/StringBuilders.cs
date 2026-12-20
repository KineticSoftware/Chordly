using System.Text;

namespace Chordly.Common;

/// <summary>
/// One reusable <see cref="StringBuilder"/> per thread for text that is built and turned into a string without an
/// <c>await</c> in between (every list tool). The builder's buffer is kept for the next call, so a call allocates only the final
/// string. A builder that grew very large is not kept, so one huge listing cannot pin memory for the life of the server.
/// </summary>
internal static class StringBuilders
{
    private const int MaxRetainedCapacity = 32 * 1024;

    [ThreadStatic]
    private static StringBuilder? t_cached;

    /// <summary>Takes the thread's cached builder (emptied) or makes a new one.</summary>
    /// <returns>An empty builder; give it back with <see cref="ToStringAndReturn"/>.</returns>
    public static StringBuilder Rent()
    {
        var sb = t_cached;
        if (sb is null)
        {
            return new StringBuilder(1024);
        }

        t_cached = null;
        return sb.Clear();
    }

    /// <summary>Builds the text and keeps the builder for the next use, unless it grew very large.</summary>
    /// <param name="sb">The builder from <see cref="Rent"/>.</param>
    /// <returns>The text.</returns>
    public static string ToStringAndReturn(StringBuilder sb)
    {
        var text = sb.ToString();
        if (sb.Capacity <= MaxRetainedCapacity)
        {
            t_cached = sb;
        }

        return text;
    }
}
