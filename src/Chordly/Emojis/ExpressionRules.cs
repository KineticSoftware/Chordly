using System.Text.RegularExpressions;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Emojis;

/// <summary>What the arguments of the emoji, sticker and sound tools may be.</summary>
internal static partial class ExpressionRules
{
    /// <summary>The largest sticker file Discord takes.</summary>
    public const int MaxStickerBytes = 512 * 1024;

    private const int MaxStickerDescription = 100;

    private static readonly (string Word, string Value)[] s_kinds = [("emoji", "emoji"), ("sticker", "sticker"), ("sound", "sound")];
    private static readonly (string Word, string Value)[] s_scopes = [("server", "server"), ("application", "application"), ("standard", "standard")];

    /// <summary>Reads the kind (emoji, sticker or sound) and scope (server, application or standard) parameters, with their defaults.</summary>
    /// <param name="kind">The kind word, or null.</param>
    /// <param name="scope">The scope word, or null.</param>
    /// <returns>The kind and the scope.</returns>
    public static (string Kind, string Scope) ReadKind(string? kind, string? scope)
        => (kind is null ? "emoji" : ToolArguments.Choice(kind, nameof(kind), s_kinds),
            scope is null ? "server" : ToolArguments.Choice(scope, nameof(scope), s_scopes));

    /// <summary>Checks an emoji name against <see cref="NamePattern"/> and trims it.</summary>
    /// <param name="name">The name given.</param>
    /// <returns>The trimmed name.</returns>
    public static string EmojiName(string name)
    {
        var trimmed = name.Trim();
        return NamePattern().IsMatch(trimmed)
            ? trimmed
            : throw new McpException("Emoji name must be 2-32 characters: letters, digits and underscores only.");
    }

    /// <summary>Parses a comma-separated list of role IDs.</summary>
    /// <param name="roles">The comma-separated IDs, or null.</param>
    /// <returns>The role IDs.</returns>
    public static List<ulong> Roles(string? roles) => [.. ToolArguments.Ids(roles, "roles")];

    /// <summary>Checks a sticker's name, description and tags, each when given.</summary>
    /// <param name="name">The name, or null.</param>
    /// <param name="description">The description, or null.</param>
    /// <param name="tags">Comma-separated tags, or null.</param>
    /// <returns>The tags as words, or null when none were given.</returns>
    public static string[]? StickerFields(string? name, string? description, string? tags)
    {
        if (name is not null)
        {
            ToolArguments.Range(name.Trim().Length, 2, 30, "name length");
        }

        if (description is { Length: > MaxStickerDescription })
        {
            throw new McpException($"description is {description.Length} characters; Discord allows at most {MaxStickerDescription}.");
        }

        if (description?.Trim().Length == 1)
        {
            throw new McpException("description must be empty or at least 2 characters.");
        }

        var tagList = tags is null ? null : ToolArguments.Words(tags);
        return tagList is not null && (tagList.Length == 0 || ToolArguments.JoinedLength(tagList) > 200)
            ? throw new McpException("tags must hold at least one word and be at most 200 characters in all.")
            : tagList;
    }

    /// <summary>Stickers are PNG (also APNG, which looks the same to a file check) or GIF.</summary>
    /// <param name="bytes">The image bytes.</param>
    /// <returns>The sticker format.</returns>
    public static StickerFormat StickerFormatOf(byte[] bytes)
    {
        try
        {
            return ImageLoader.Detect(bytes, "The sticker image") switch
            {
                ImageFormat.Png => StickerFormat.Png,
                ImageFormat.Gif => StickerFormat.Gif,
                _ => throw new McpException("A sticker image must be PNG or GIF."),
            };
        }
        catch (ArgumentException ex)
        {
            throw new McpException("A sticker image must be PNG or GIF.", ex);
        }
    }

    /// <summary>Matches a valid emoji name: 2 to 32 letters, digits and underscores.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex("^[A-Za-z0-9_]{2,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
