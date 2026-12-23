using System.Globalization;
using System.Text;

namespace Chordly.Common;

/// <summary>
/// Builds the "Retrieved N things:" text of the list tools in one pass into one builder. The older shape (a LINQ ordering, a
/// string per line, then <c>string.Join</c>) copied every line three times; for 500 channels that was about 210 KB for 30 KB of text.
/// </summary>
internal static class ListText
{
    /// <summary>Writes <c>header</c>, then one line per item, separated by a newline.</summary>
    /// <param name="header">What the lines are, for the first line.</param>
    /// <param name="count">How many things are listed.</param>
    /// <param name="items">The items, one line each.</param>
    /// <param name="appendLine">Writes one item's line (without a line break).</param>
    /// <typeparam name="T">The type of an item.</typeparam>
    /// <returns>The finished text.</returns>
    public static string Build<T>(string header, int count, IReadOnlyList<T> items, Action<StringBuilder, T> appendLine)
    {
        var sb = StringBuilders.Rent();
        Append(sb, header, count, items, appendLine);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Like <see cref="Build"/>, into a builder that already holds or will get more text.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="header">What the lines are, for the first line.</param>
    /// <param name="count">How many things are listed.</param>
    /// <param name="items">The items, one line each.</param>
    /// <param name="appendLine">Writes one item's line (without a line break).</param>
    /// <typeparam name="T">The type of an item.</typeparam>
    public static void Append<T>(StringBuilder sb, string header, int count, IReadOnlyList<T> items, Action<StringBuilder, T> appendLine)
    {
        sb.Append("Retrieved ").Append(count).Append(' ').Append(header).Append(":\n");
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            appendLine(sb, items[i]);
        }
    }

    /// <summary>
    /// A copy of <paramref name="items"/> in order of <paramref name="key"/> (ascending, or descending), keeping the original order
    /// among equal keys like <c>OrderBy</c> does. Channels share positions across categories, so an unstable sort would reshuffle them.
    /// </summary>
    /// <param name="items">The items to order.</param>
    /// <param name="key">The sort key of an item.</param>
    /// <param name="descending">True for the largest key first.</param>
    /// <typeparam name="T">The type of an item.</typeparam>
    /// <returns>The sorted copy.</returns>
    public static T[] Ordered<T>(IReadOnlyList<T> items, Func<T, int> key, bool descending = false)
    {
        var copy = new T[items.Count];
        var keys = new long[items.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            copy[i] = items[i];

            // High half: the key; low half: the original index, which settles ties. For descending order the key is bitwise
            // inverted (not negated): ~k reverses the order of every int, including int.MinValue, which -k would overflow.
            var k = key(items[i]);
            keys[i] = ((long)(descending ? ~k : k) << 32) | (uint)i;
        }

        Array.Sort(keys, copy);
        return copy;
    }

    /// <summary>A number in the invariant culture.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The digits.</returns>
    internal static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
