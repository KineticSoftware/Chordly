namespace Chordly.Configuration;

/// <summary>How the text of a setting is read.</summary>
internal static class SettingText
{
    /// <summary>Trims a setting and treats empty text as not set.</summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The trimmed value, or null.</returns>
    internal static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == trimmed[^1] && trimmed[0] is '"' or '\'')
        {
            trimmed = trimmed[1..^1].Trim();
        }

        return trimmed.Length == 0 ? null : trimmed;
    }
}
