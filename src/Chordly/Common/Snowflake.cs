using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Chordly.Common;

/// <summary>
/// A Discord ID that knows what it names, so the compiler refuses a channel ID where a server ID belongs. Each kind has
/// a short name, such as <c>GuildId</c>, in <c>GlobalUsings.cs</c>. There is no conversion to or from <c>ulong</c>: write
/// <see cref="Value"/> where the number leaves for Discord, and <c>new</c> where it comes in.
/// </summary>
/// <param name="Value">The number Discord knows the thing by.</param>
/// <typeparam name="TKind">What the ID names.</typeparam>
[SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Callers use the short names in GlobalUsings.cs, as in GuildId.Require.")]
public readonly record struct Snowflake<TKind>(ulong Value) : ISpanFormattable
    where TKind : struct, ISnowflakeKind
{
    /// <summary>Parses a required ID parameter; see <see cref="SnowflakeParser.Require(string?, string)"/>.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The ID.</returns>
    public static Snowflake<TKind> Require([NotNull] string? value, string parameterName)
        => new(SnowflakeParser.Require(value, parameterName));

    /// <summary>Parses a required ID taken from part of a text, such as one word of a list.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The ID.</returns>
    public static Snowflake<TKind> Require(ReadOnlySpan<char> value, string parameterName)
        => new(SnowflakeParser.Require(value, parameterName));

    /// <summary>Parses an optional ID parameter; blank means not provided.</summary>
    /// <param name="value">The text to parse, or null.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The ID, or null when the text is empty.</returns>
    public static Snowflake<TKind>? Optional(string? value, string parameterName)
        => SnowflakeParser.Optional(value, parameterName) is { } id ? new Snowflake<TKind>(id) : null;

    /// <summary>The digits alone, as messages and request routes need them.</summary>
    /// <returns>The number as text.</returns>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The digits alone, for callers that name a culture as they would for a number.</summary>
    /// <param name="provider">The culture, or null.</param>
    /// <returns>The number as text.</returns>
    public string ToString(IFormatProvider? provider) => Value.ToString(provider);

    /// <summary>The number in the format asked for, so interpolation can format it without a string in between.</summary>
    /// <param name="format">A numeric format, or null.</param>
    /// <param name="formatProvider">The culture, or null.</param>
    /// <returns>The number as text.</returns>
    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    /// <summary>Writes the number into a buffer, without allocating.</summary>
    /// <param name="destination">Where to write.</param>
    /// <param name="charsWritten">Receives how many characters were written.</param>
    /// <param name="format">A numeric format, or empty.</param>
    /// <param name="provider">The culture, or null.</param>
    /// <returns>False when the buffer is too small.</returns>
    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        => Value.TryFormat(destination, out charsWritten, format, provider);
}
