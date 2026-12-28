using System.Text;

namespace Chordly.Common;

/// <summary>
/// A few <see cref="StringBuilder"/>s that every thread shares, so that text of any usual length is built in a buffer that is
/// already there. The builders do not belong to a thread: the runtime ends threads that have had no work for some seconds, and
/// with one builder per thread the first long answer after a pause had to grow a new one. The number of builders and the size of
/// each are limited, and so is the memory they keep.
/// </summary>
/// <param name="maxKept">How many builders are kept. When more are in use at once, the others are made for one use.</param>
/// <param name="maxCapacity">The most characters a builder may have room for and still be kept.</param>
internal sealed class StringBuilderPool(int maxKept, int maxCapacity)
{
    private const int FirstCapacity = 1024;

    private readonly StringBuilder?[] _kept = new StringBuilder?[maxKept];

    /// <summary>Takes a kept builder (emptied) or makes a new one.</summary>
    /// <returns>An empty builder that nothing else uses until it is given back with <see cref="ToStringAndReturn(StringBuilder)"/>.</returns>
    public StringBuilder Rent()
    {
        for (var i = 0; i < _kept.Length; i++)
        {
            // The exchange decides between two threads that saw the same builder.
            if (_kept[i] is { } sb && Interlocked.CompareExchange(ref _kept[i], null, sb) == sb)
            {
                return sb.Clear();
            }
        }

        return new StringBuilder(FirstCapacity);
    }

    /// <summary>
    /// Builds the text and keeps the builder for the next use, unless it grew too large or enough are kept. Do not touch the builder
    /// afterwards, and do not give it back twice: another thread may already be writing to it.
    /// </summary>
    /// <param name="sb">The builder from <see cref="Rent"/>.</param>
    /// <returns>The text.</returns>
    public string ToStringAndReturn(StringBuilder sb)
    {
        var text = sb.ToString();
        Return(sb);
        return text;
    }

    /// <summary>Like <see cref="ToStringAndReturn(StringBuilder)"/>, for a text whose first line is known only at the end.</summary>
    /// <remarks>Inserting that line would split the builder, and joining the pieces costs its next use a whole new buffer.</remarks>
    /// <param name="sb">The builder from <see cref="Rent"/>.</param>
    /// <param name="before">What comes before the builder's text.</param>
    /// <returns>Both as one text.</returns>
    public string ToStringAndReturn(StringBuilder sb, string before)
    {
        var text = string.Create(before.Length + sb.Length, (Before: before, After: sb), static (span, parts) =>
        {
            parts.Before.CopyTo(span);
            parts.After.CopyTo(0, span[parts.Before.Length..], parts.After.Length);
        });
        Return(sb);
        return text;
    }

    /// <summary>
    /// Keeps a builder for the next use, unless it grew too large or enough are kept. For a text that is not wanted after all; the
    /// rule of <see cref="ToStringAndReturn(StringBuilder)"/> holds here too: do not touch the builder afterwards.
    /// </summary>
    /// <param name="sb">The builder from <see cref="Rent"/>.</param>
    public void Return(StringBuilder sb)
    {
        if (sb.Capacity > maxCapacity)
        {
            return;
        }

        for (var i = 0; i < _kept.Length; i++)
        {
            if (_kept[i] is null && Interlocked.CompareExchange(ref _kept[i], sb, null) is null)
            {
                break;
            }
        }
    }
}
