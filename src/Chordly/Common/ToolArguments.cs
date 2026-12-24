using System.Diagnostics.CodeAnalysis;
using System.Text;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Common;

/// <summary>Small argument checks shared by tools; every failure is an actionable <see cref="McpException"/>.</summary>
internal static class ToolArguments
{
    /// <summary>Refuses empty or white-space text.</summary>
    /// <param name="value">The argument.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <returns>The text.</returns>
    public static string RequireText([NotNull] string? value, string name)
        => string.IsNullOrWhiteSpace(value) ? throw new McpException($"{name} is required.") : value;

    /// <summary>
    /// Refuses a list with a <c>null</c> entry. A client can send one whatever the item type says, and reading it would fail with
    /// an error the caller never sees.
    /// </summary>
    /// <typeparam name="T">The entry type.</typeparam>
    /// <param name="items">The list.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <param name="what">What belongs in an entry, for the error message.</param>
    public static void RequireEntries<T>(IReadOnlyList<T> items, string name, string what)
        where T : class
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is null)
            {
                throw new McpException($"{name}[{i}] is null. Put {what} there or remove the entry, and call the tool again.");
            }
        }
    }

    /// <summary>Checks that a number that may be absent is within a range.</summary>
    /// <param name="value">The argument.</param>
    /// <param name="min">The smallest allowed value.</param>
    /// <param name="max">The largest allowed value.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <returns>The number, or null when absent.</returns>
    public static int? OptionalRange(int? value, int min, int max, string name)
        => value is { } v && (v < min || v > max) ? throw new McpException($"{name} must be between {min} and {max}.") : value;

    /// <summary>Checks that a number is within a range.</summary>
    /// <param name="value">The argument.</param>
    /// <param name="min">The smallest allowed value.</param>
    /// <param name="max">The largest allowed value.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <returns>The number.</returns>
    public static int Range(int value, int min, int max, string name)
        => value < min || value > max ? throw new McpException($"{name} must be between {min} and {max}.") : value;

    /// <summary>Splits a comma-separated list into trimmed, non-empty words.</summary>
    /// <param name="csv">The comma-separated text, or null.</param>
    /// <returns>The words.</returns>
    public static string[] Words(string? csv)
        => csv is null ? [] : csv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Walks a comma-separated list one trimmed, non-empty word at a time, without allocating (use <see cref="Words"/> when the words must outlive the loop).</summary>
    /// <param name="csv">The comma-separated text, or null.</param>
    /// <returns>An enumerator over the words.</returns>
    public static WordEnumerator EnumerateWords(string? csv) => new(csv);

    /// <summary>The length the words would have once joined with commas, without building the joined text.</summary>
    /// <param name="words">The words.</param>
    /// <returns>The length.</returns>
    public static int JoinedLength(string[] words)
    {
        var total = Math.Max(words.Length - 1, 0);
        foreach (var word in words)
        {
            total += word.Length;
        }

        return total;
    }

    /// <summary>Enumerates the words of a comma-separated list as spans of the original text.</summary>
    internal ref struct WordEnumerator
    {
        private ReadOnlySpan<char> _rest;

        /// <summary>Starts at the first word of <paramref name="csv"/>.</summary>
        /// <param name="csv">The comma-separated text, or null.</param>
        public WordEnumerator(string? csv)
        {
            _rest = csv;
            Current = default;
        }

        /// <summary>The word the enumerator is on.</summary>
        public ReadOnlySpan<char> Current { get; private set; }

        /// <summary>Lets <c>foreach</c> use the enumerator itself.</summary>
        /// <returns>This enumerator.</returns>
        public readonly WordEnumerator GetEnumerator() => this;

        /// <summary>Moves to the next word that is not empty once trimmed.</summary>
        /// <returns>False when there are no more words.</returns>
        public bool MoveNext()
        {
            while (!_rest.IsEmpty)
            {
                var comma = _rest.IndexOf(',');
                ReadOnlySpan<char> part;
                if (comma < 0)
                {
                    part = _rest;
                    _rest = default;
                }
                else
                {
                    part = _rest[..comma];
                    _rest = _rest[(comma + 1)..];
                }

                part = part.Trim();
                if (!part.IsEmpty)
                {
                    Current = part;
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Parses a comma-separated list of IDs, dropping repeats.</summary>
    /// <param name="csv">The comma-separated IDs, or null.</param>
    /// <param name="name">The tool parameter name for error messages.</param>
    /// <returns>The distinct IDs in order.</returns>
    public static ulong[] Ids(string? csv, string name)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var most = csv.AsSpan().Count(',') + 1;
        Span<ulong> found = most <= 32 ? stackalloc ulong[32] : new ulong[most];
        var count = 0;
        foreach (var word in EnumerateWords(csv))
        {
            var id = SnowflakeParser.Require(word, name);
            if (!found[..count].Contains(id))
            {
                found[count++] = id;
            }
        }

        return count == 0 ? [] : found[..count].ToArray();
    }

    /// <summary>
    /// Matches <paramref name="value"/> to one of <paramref name="choices"/> ignoring case, spaces, hyphens and underscores,
    /// so <c>VeryHigh</c>, <c>very_high</c> and <c>very high</c> all work. Throws a message that lists the choices.
    /// </summary>
    /// <param name="value">The word given.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <param name="choices">The allowed words and what each stands for.</param>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <returns>The value of the matching word.</returns>
    public static T Choice<T>(ReadOnlySpan<char> value, string name, params ReadOnlySpan<(string Word, T Value)> choices)
    {
        foreach (var (word, result) in choices)
        {
            if (SameWord(word, value))
            {
                return result;
            }
        }

        var words = new StringBuilder();
        foreach (var (word, _) in choices)
        {
            words.Append(words.Length == 0 ? string.Empty : ", ").Append(word);
        }

        throw new McpException($"{name} must be one of: {words}.");
    }

    /// <summary>Whether two words are the same once case, spaces, hyphens and underscores are ignored; allocates nothing.</summary>
    /// <param name="a">The first word.</param>
    /// <param name="b">The second word.</param>
    /// <returns>True when they match.</returns>
    private static bool SameWord(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int i = 0, j = 0;
        while (true)
        {
            while (i < a.Length && a[i] is '_' or '-' or ' ')
            {
                i++;
            }

            while (j < b.Length && b[j] is '_' or '-' or ' ')
            {
                j++;
            }

            if (i == a.Length || j == b.Length)
            {
                return i == a.Length && j == b.Length;
            }

            if (char.ToLowerInvariant(a[i++]) != char.ToLowerInvariant(b[j++]))
            {
                return false;
            }
        }
    }

    /// <summary>Audit-log reason header, or null when none was given.</summary>
    /// <param name="reason">The reason text.</param>
    /// <returns>The request properties carrying the reason, or null.</returns>
    public static RestRequestProperties? Reason(string? reason)
        => string.IsNullOrWhiteSpace(reason) ? null : new RestRequestProperties { AuditLogReason = reason.Trim() };

    /// <summary>Refuses empty text and text longer than a message can be.</summary>
    /// <param name="message">The message text.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <param name="max">The longest allowed text.</param>
    public static void RequireMessageLength(string message, string name, int max = 2000)
    {
        RequireText(message, name);
        if (message.Length > max)
        {
            throw new McpException($"{name} is {message.Length} characters; Discord allows at most {max}.");
        }
    }
}
