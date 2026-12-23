namespace Chordly.Configuration;

/// <summary>How the text of a setting is read, and when an error may repeat it.</summary>
internal static class SettingText
{
    /// <summary>The shortest secret there can be: an HTTP token. A bot token is much longer.</summary>
    internal const int ShortestSecret = 16;

    /// <summary>A typed value for an error message, unless it is long enough to be a token put in the wrong place.</summary>
    /// <param name="value">The value as it was given.</param>
    /// <returns>The value in quotes, or a note that it is not shown.</returns>
    internal static string Quoted(string value) => value.Length < ShortestSecret ? $"'{value}'" : "(not shown, in case it is a token)";

    /// <summary>Whether a listen address may be repeated: one with a scheme and no user name is an address, not a token.</summary>
    /// <param name="urls">The listen addresses as given.</param>
    /// <returns>True when it cannot be a token.</returns>
    internal static bool CanShowAddress(string urls)
        => urls.Length < ShortestSecret || (urls.Contains("://", StringComparison.Ordinal) && !urls.Contains('@', StringComparison.Ordinal));

    /// <summary>
    /// Whether the path of a persona or picture file may be repeated. A token put there is long, has neither a root nor a file
    /// extension and is not a file that is here. Token files have a stricter rule.
    /// </summary>
    /// <param name="path">The path as given.</param>
    /// <returns>True when it cannot be a token.</returns>
    internal static bool CanShowPath(string path)
        => path.Length < ShortestSecret || Path.IsPathRooted(path) || Path.GetExtension(path.AsSpan()).Length is > 1 and <= 6 || File.Exists(path);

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
