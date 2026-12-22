using System.Globalization;
using ModelContextProtocol;

namespace Chordly.Events;

/// <summary>The times given for events and server settings.</summary>
internal static class EventTimes
{
    /// <summary>Reads an ISO 8601 time, taking a time without an offset as UTC.</summary>
    /// <param name="text">The text given.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The time.</returns>
    public static DateTimeOffset Parse(string text, string parameterName)
        => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            ? value
            : throw new McpException($"{parameterName} must be an ISO 8601 timestamp such as 2027-01-15T18:00:00Z, got '{text}'.");
}
