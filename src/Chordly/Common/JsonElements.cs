using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Chordly.Common;

/// <summary>Reading JSON in place, where a field can be missing or null and its text is wanted without a string of its own.</summary>
internal static class JsonElements
{
    /// <summary>A field of an object.</summary>
    /// <param name="element">The object, or anything else, which has no fields.</param>
    /// <param name="name">The field's name.</param>
    /// <returns>The field, or an element of kind <see cref="JsonValueKind.Undefined"/> when there is none.</returns>
    public static JsonElement Field(this JsonElement element, ReadOnlySpan<byte> name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var field) ? field : default;

    /// <summary>Whether there is a value: not a missing field and not <c>null</c>.</summary>
    /// <param name="element">The element.</param>
    /// <returns>True when there is one.</returns>
    public static bool HasValue(this JsonElement element) => element.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);

    /// <summary>How many characters are enough for any text inside an element: its length in the JSON.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The number of characters.</returns>
    public static int MaxTextLength(this JsonElement element) => JsonMarshal.GetRawUtf8Value(element).Length;

    /// <summary>Writes a JSON string's text, with its escapes resolved, into a buffer.</summary>
    /// <param name="element">The string, or a missing field or <c>null</c>.</param>
    /// <param name="buffer">Room for at least <see cref="MaxTextLength"/> characters.</param>
    /// <param name="text">The text, which is part of the buffer and holds until the next text is written there.</param>
    /// <returns>False when there is no value.</returns>
    public static bool TryGetText(this JsonElement element, Span<char> buffer, out ReadOnlySpan<char> text)
    {
        if (!element.HasValue())
        {
            text = default;
            return false;
        }

        var reader = new Utf8JsonReader(JsonMarshal.GetRawUtf8Value(element));
        reader.Read();
        text = buffer[..reader.CopyString(buffer)];
        return true;
    }

    /// <summary>Whether a JSON string's text has some other text in it, whatever the case of either.</summary>
    /// <param name="element">The string, or a missing field or <c>null</c>, which has no text in it.</param>
    /// <param name="wanted">The text to look for.</param>
    /// <returns>True when it has.</returns>
    public static bool ContainsText(this JsonElement element, string wanted)
    {
        if (!element.HasValue())
        {
            return false;
        }

        var buffer = ArrayPool<char>.Shared.Rent(element.MaxTextLength());
        try
        {
            return element.TryGetText(buffer, out var text) && text.Contains(wanted, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    /// <summary>Adds a JSON string's text to a builder.</summary>
    /// <param name="element">The string, or a missing field or <c>null</c>, which adds nothing.</param>
    /// <param name="sb">The builder the text is added to.</param>
    public static void AppendTextTo(this JsonElement element, StringBuilder sb)
    {
        if (!element.HasValue())
        {
            return;
        }

        var buffer = ArrayPool<char>.Shared.Rent(element.MaxTextLength());
        try
        {
            if (element.TryGetText(buffer, out var text))
            {
                sb.Append(text);
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    /// <summary>A JSON string's text as a string of its own.</summary>
    /// <param name="element">The string, or a missing field or <c>null</c>.</param>
    /// <returns>The text, or null when there is no value.</returns>
    public static string? TextOrNull(this JsonElement element) => element.HasValue() ? element.GetString() : null;

    /// <summary>Reads a Discord ID, which is a number sent as a string, without making the string.</summary>
    /// <param name="element">The ID.</param>
    /// <returns>The number.</returns>
    /// <exception cref="FormatException">The element is not an ID.</exception>
    public static ulong GetId(this JsonElement element)
        => ulong.Parse(JsonMarshal.GetRawUtf8Value(element).Trim((byte)'"'), NumberStyles.None, CultureInfo.InvariantCulture);
}
