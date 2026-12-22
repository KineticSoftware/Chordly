using Chordly.Common;
using ModelContextProtocol;

namespace Chordly.Server;

/// <summary>The extra sections <c>get_server</c> can add: reading which ones were asked for, and putting each under its title.</summary>
internal static class ServerSections
{
    private static readonly string[] s_includes =
        ["preview", "vanity_url", "widget", "welcome_screen", "new_member_welcome", "onboarding", "join_requests", "integrations", "voice_regions", "templates", "prune_estimate"];

    /// <summary>Parses the comma-separated list of extra sections and refuses a word that names none.</summary>
    /// <param name="include">The comma-separated names, or null.</param>
    /// <returns>The section names, without repeats, in the order given.</returns>
    public static string[] Parse(string? include)
    {
        Span<int> found = stackalloc int[s_includes.Length];
        var count = 0;
        foreach (var word in ToolArguments.EnumerateWords(include))
        {
            var index = IndexOf(word);
            if (index < 0)
            {
                throw new McpException($"include '{word}' is not known. Use any of: {string.Join(", ", s_includes)}.");
            }

            if (!found[..count].Contains(index))
            {
                found[count++] = index;
            }
        }

        if (count == 0)
        {
            return [];
        }

        var result = new string[count];
        for (var i = 0; i < count; i++)
        {
            result[i] = s_includes[found[i]];
        }

        return result;
    }

    /// <summary>One extra section; a failure (usually a missing permission) is shown in its place so the other sections still arrive.</summary>
    /// <param name="title">The section's title.</param>
    /// <param name="load">Builds the body.</param>
    /// <returns>The section: its title and body.</returns>
    public static async Task<string> UnderTitleAsync(string title, Func<Task<string>> load)
    {
        try
        {
            return $"{title}:\n{await load()}";
        }
        catch (McpException ex)
        {
            return $"{title}: not available. {ex.Message}";
        }
    }

    /// <summary>Finds a section by name, ignoring case and treating hyphens and spaces as underscores, without building a new string.</summary>
    /// <param name="word">The name as given.</param>
    /// <returns>The index in the list of sections, or -1 when it names none.</returns>
    private static int IndexOf(ReadOnlySpan<char> word)
    {
        for (var k = 0; k < s_includes.Length; k++)
        {
            var key = s_includes[k];
            if (key.Length != word.Length)
            {
                continue;
            }

            var same = true;
            for (var i = 0; i < key.Length && same; i++)
            {
                same = (word[i] is '-' or ' ' ? '_' : char.ToLowerInvariant(word[i])) == key[i];
            }

            if (same)
            {
                return k;
            }
        }

        return -1;
    }
}
