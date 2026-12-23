using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Emojis;

/// <summary>Accepts a Unicode emoji, or a custom server emoji as <c>name:id</c>, <c>&lt;:name:id&gt;</c> or <c>&lt;a:name:id&gt;</c>.</summary>
internal static partial class EmojiParser
{
    /// <summary>Matches a custom emoji written as <c>&lt;:name:id&gt;</c>, <c>name:id</c>.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex(@"^(?:<a?:)?(?<name>\w{2,32}):(?<id>\d{15,20})>?$", RegexOptions.CultureInvariant)]
    private static partial Regex Custom();

    /// <summary>Matches a text shortcode such as <c>:smile:</c>, which Discord cannot use as a reaction.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex(@"^:\w+:$", RegexOptions.CultureInvariant)]
    private static partial Regex Shortcode();

    /// <summary>Turns the emoji text a tool was given into a reaction emoji: a custom emoji (<c>name:id</c>) or a Unicode character.</summary>
    /// <param name="input">The emoji text.</param>
    /// <param name="name">The tool parameter name for error messages.</param>
    /// <returns>The emoji to react with.</returns>
    public static ReactionEmojiProperties Parse([NotNull] string? input, string name = "emoji")
    {
        var text = ToolArguments.RequireText(input, name).Trim();

        if (Custom().Match(text) is { Success: true } custom)
        {
            // The pattern allows 20 digits, which can exceed what a snowflake holds.
            return ulong.TryParse(custom.Groups["id"].ValueSpan, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
                ? new ReactionEmojiProperties(custom.Groups["name"].Value, id)
                : throw new McpException($"{name} '{text}' has an emoji ID that is too large to be a Discord ID.");
        }

        if (Shortcode().IsMatch(text))
        {
            throw new McpException($"{name} '{text}' is a shortcode. Pass the Unicode character itself, or a custom emoji as name:id.");
        }

        // A Unicode emoji becomes part of the request's address, where one or two dots are a step through it, not a name.
        if (text is "." or "..")
        {
            throw new McpException($"{name} '{text}' is not an emoji. Pass the Unicode character itself, or a custom emoji as name:id.");
        }

        return new ReactionEmojiProperties(text);
    }
}
