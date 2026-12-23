using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace Chordly.Invites;

/// <summary>Invite codes, given bare or as links.</summary>
internal static partial class InviteCodes
{
    /// <summary>Takes the code out of an invite link, or accepts a bare code.</summary>
    /// <param name="input">A code or an invite link.</param>
    /// <returns>The invite code.</returns>
    public static string Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new McpException("inviteCode is required.");
        }

        var text = input.Trim();
        if (text.Contains('/', StringComparison.Ordinal))
        {
            // https://discord.gg/<code>, https://discord.com/invite/<code>, discord.gg/<code>
            var withScheme = text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text;
            if (Uri.TryCreate(withScheme, UriKind.Absolute, out var uri))
            {
                var path = uri.AbsolutePath.AsSpan().Trim('/');
                text = path[(path.LastIndexOf('/') + 1)..].ToString();
            }
        }

        return Pattern().IsMatch(text) ? text : throw new McpException($"'{input}' is not a valid invite code or discord.gg link.");
    }

    /// <summary>What an invite code looks like.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[A-Za-z0-9-]{2,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
