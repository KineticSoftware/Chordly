using System.Text.Json.Nodes;

namespace Chordly.Common;

/// <summary>
/// Builds the raw JSON body of an edit request. A field the caller left out (null) is not written, so Discord keeps its value;
/// the few fields that can be cleared are written explicitly where the tool needs it.
/// </summary>
internal static class RequestBody
{
    /// <summary>Writes a text field unless it is null.</summary>
    /// <param name="body">The body being built.</param>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The value, or null to leave the field out.</param>
    public static void Set(this JsonObject body, string key, string? value)
    {
        if (value is not null)
        {
            body[key] = value;
        }
    }

    /// <summary>Writes a true/false field unless it is null.</summary>
    /// <param name="body">The body being built.</param>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The value, or null to leave the field out.</param>
    public static void Set(this JsonObject body, string key, bool? value)
    {
        if (value is { } flag)
        {
            body[key] = flag;
        }
    }

    /// <summary>Writes a whole-number field unless it is null.</summary>
    /// <param name="body">The body being built.</param>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The value, or null to leave the field out.</param>
    public static void Set(this JsonObject body, string key, int? value)
    {
        if (value is { } number)
        {
            body[key] = number;
        }
    }

    /// <summary>Writes a decimal field unless it is null.</summary>
    /// <param name="body">The body being built.</param>
    /// <param name="key">The field name Discord uses.</param>
    /// <param name="value">The value, or null to leave the field out.</param>
    public static void Set(this JsonObject body, string key, double? value)
    {
        if (value is { } number)
        {
            body[key] = number;
        }
    }
}
