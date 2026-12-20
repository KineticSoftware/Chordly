using System.Diagnostics.CodeAnalysis;
using ModelContextProtocol;

namespace Chordly.Common;

/// <summary>Parses Discord snowflake IDs. Tools accept IDs as strings (JSON numbers lose precision above 2^53).</summary>
internal static class SnowflakeParser
{
    /// <summary>Parses a Discord ID: decimal digits that fit an unsigned 64-bit number.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="id">Receives the ID.</param>
    /// <returns>True when the text is an ID.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out ulong id)
        => TryParse(value.AsSpan(), out id);

    /// <summary>Parses a Discord ID from part of a text, such as one word of a list, without copying it into a string.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="id">Receives the ID.</param>
    /// <returns>True when the text is an ID.</returns>
    public static bool TryParse(ReadOnlySpan<char> value, out ulong id)
    {
        id = 0;
        var span = value.Trim();
        if (span.IsEmpty || span.Length > 20)
        {
            return false;
        }

        foreach (var c in span)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return ulong.TryParse(span, out id) && id != 0;
    }

    /// <summary>Parses a required ID parameter or throws an <see cref="McpException"/> naming the parameter.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The ID.</returns>
    public static ulong Require([NotNull] string? value, string parameterName)
        => TryParse(value, out var id) ? id : throw Failure(value, parameterName);

    /// <summary>Parses a required ID taken from part of a text, such as one word of a list, or throws an <see cref="McpException"/> naming the parameter.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The ID.</returns>
    public static ulong Require(ReadOnlySpan<char> value, string parameterName)
        => TryParse(value, out var id) ? id : throw Failure(value, parameterName);

    /// <summary>The error for a value that is not an ID: it says the parameter is required when the value is blank, and shows the value otherwise.</summary>
    /// <param name="value">The text that is not an ID.</param>
    /// <param name="parameterName">The tool parameter name for the message.</param>
    /// <returns>The exception to throw.</returns>
    public static McpException Failure(ReadOnlySpan<char> value, string parameterName)
        => value.IsWhiteSpace()
            ? new McpException($"{parameterName} is required.")
            : new McpException($"{parameterName} must be a Discord ID (digits only), got '{value}'.");

    /// <summary>Parses an optional ID parameter; blank means not provided.</summary>
    /// <param name="value">The text to parse, or null.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The ID, or null when the text is empty.</returns>
    public static ulong? Optional(string? value, string parameterName)
        => string.IsNullOrWhiteSpace(value) ? null : Require(value, parameterName);

    /// <summary>Parses a comma-separated list of IDs; blank means none, and a repeated ID counts once.</summary>
    /// <param name="value">The text to parse, or null.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The IDs in the order given.</returns>
    public static List<ulong> List(string? value, string parameterName)
        => [.. ToolArguments.Ids(value, parameterName)];

}
