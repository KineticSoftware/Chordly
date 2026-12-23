using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;

namespace Chordly.Events;

/// <summary>Event times as Discord takes them: whole seconds in UTC.</summary>
internal static class EventTimes
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>Writes a time the way a request body wants it.</summary>
    /// <param name="time">The time, in any offset.</param>
    /// <returns>The text, in UTC.</returns>
    public static string Write(DateTimeOffset time) => time.UtcDateTime.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>Adds a time argument to a request body: left out when not given, null when empty.</summary>
    /// <param name="body">The request body.</param>
    /// <param name="key">The field to set.</param>
    /// <param name="value">The argument, or null.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    public static void Add(JsonObject body, string key, string? value, string name)
    {
        if (value is not null)
        {
            body[key] = value.AsSpan().IsWhiteSpace() ? null : Write(IsoTime.Parse(value, name));
        }
    }
}
