using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace Chordly.Server;

/// <summary>Server template codes, checked because a code becomes part of the request's address.</summary>
internal static partial class TemplateCodes
{
    /// <summary>Accepts a bare template code and nothing that could change where the request goes.</summary>
    /// <param name="input">The code as given.</param>
    /// <returns>The code without surrounding spaces.</returns>
    public static string Parse(string input)
    {
        var text = input.Trim();
        return Pattern().IsMatch(text) ? text : throw new McpException($"'{input}' is not a template code. get_server with include templates shows the code.");
    }

    /// <summary>What a template code looks like.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[A-Za-z0-9_-]{2,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
