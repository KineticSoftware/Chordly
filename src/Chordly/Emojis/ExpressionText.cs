using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Emojis;

/// <summary>How emojis, stickers and soundboard sounds are written for the model.</summary>
internal static class ExpressionText
{
    /// <summary>Lists emojis, or says there are none.</summary>
    /// <param name="emojis">The emojis.</param>
    /// <param name="header">What they are, for the first line.</param>
    /// <typeparam name="T">The kind of emoji.</typeparam>
    /// <returns>The text.</returns>
    public static string Emojis<T>(IReadOnlyList<T> emojis, string header)
        where T : CustomEmoji
        => emojis.Count == 0
            ? $"No {header} found."
            : ListText.Build(
                header,
                emojis.Count,
                emojis,
                static (sb, e) =>
                {
                    sb.Append("- ").Append(e.Name).Append(" (ID: ").Append(e.Id).Append(')');
                    if (e.Animated)
                    {
                        sb.Append(" [animated]");
                    }
                });

    /// <summary>One emoji as text, with the roles it is limited to when it belongs to a server.</summary>
    /// <param name="emoji">The emoji.</param>
    /// <returns>The text.</returns>
    public static string Emoji(CustomEmoji emoji)
    {
        var sb = StringBuilders.Rent();
        sb.Append("Emoji: **").Append(emoji.Name).Append("** (ID: ").Append(emoji.Id).Append(")\nAnimated: ").Append(emoji.Animated);
        if (emoji is GuildEmoji guildEmoji)
        {
            sb.Append("\nUsable by roles: ");
            if (guildEmoji.AllowedRoles is { Count: > 0 } roles)
            {
                for (var i = 0; i < roles.Count; i++)
                {
                    sb.Append(i == 0 ? string.Empty : ", ").Append(roles[i]);
                }
            }
            else
            {
                sb.Append("everyone");
            }
        }

        sb.Append("\nUsage: <").Append(emoji.Animated ? "a" : string.Empty).Append(':').Append(emoji.Name).Append(':').Append(emoji.Id).Append('>');
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>One sticker as text.</summary>
    /// <param name="sticker">The sticker.</param>
    /// <returns>The text.</returns>
    public static string Sticker(Sticker sticker)
    {
        var sb = StringBuilders.Rent();
        sb.Append("Sticker: **").Append(sticker.Name).Append("** (ID: ").Append(sticker.Id).Append(")\nFormat: ").Append(CultureInfo.InvariantCulture, $"{sticker.Format}")
            .Append("\nDescription: ").Append(string.IsNullOrEmpty(sticker.Description) ? "none" : sticker.Description).Append("\nTags: ");
        if (sticker.Tags.Count == 0)
        {
            sb.Append("none");
        }
        else
        {
            AppendTags(sb, sticker.Tags);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Lists a server's stickers, or says there are none.</summary>
    /// <param name="stickers">The stickers.</param>
    /// <returns>The text.</returns>
    public static string Stickers(IReadOnlyList<GuildSticker> stickers)
        => stickers.Count == 0
            ? "No custom stickers found on this server."
            : ListText.Build(
                "custom stickers",
                stickers.Count,
                stickers,
                static (sb, s) =>
                {
                    sb.Append("- ").Append(s.Name).Append(" (ID: ").Append(s.Id).Append(") | ").Append(CultureInfo.InvariantCulture, $"{s.Format}").Append(" | tags: ");
                    AppendTags(sb, s.Tags);
                });

    /// <summary>Lists Discord's sticker packs with the stickers in each.</summary>
    /// <param name="packs">The packs.</param>
    /// <returns>The text.</returns>
    public static string Packs(IReadOnlyList<StickerPack> packs)
        => packs.Count == 0
            ? "No sticker packs found."
            : ListText.Build(
                "sticker packs",
                packs.Count,
                packs,
                static (sb, p) =>
                {
                    sb.Append("- ").Append(p.Name).Append(" (").Append(p.Stickers.Count).Append(" stickers): ");
                    for (var i = 0; i < p.Stickers.Count; i++)
                    {
                        sb.Append(i == 0 ? string.Empty : ", ").Append(p.Stickers[i].Name).Append(" (ID: ").Append(p.Stickers[i].Id).Append(')');
                    }
                });

    /// <summary>One line describing a sound: name, ID, volume, emoji, availability and who made it.</summary>
    /// <param name="sound">The sound as Discord sent it.</param>
    /// <returns>The line.</returns>
    public static string Sound(JsonNode? sound)
    {
        var sb = StringBuilders.Rent();
        AppendSound(sb, sound);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Lists soundboard sounds.</summary>
    /// <param name="header">What they are, for the first line.</param>
    /// <param name="sounds">The sounds as Discord sent them.</param>
    /// <returns>The text.</returns>
    public static string Sounds(string header, JsonArray sounds)
        => ListText.Build(header, sounds.Count, (IReadOnlyList<JsonNode?>)[.. sounds], static (sb, s) => AppendSound(sb, s));

    /// <summary>Adds one line describing a sound.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="sound">The sound as Discord sent it.</param>
    private static void AppendSound(StringBuilder sb, JsonNode? sound)
    {
        sb.Append(CultureInfo.InvariantCulture, $"- {sound?["name"]} (ID: {sound?["sound_id"]}) | volume {sound?["volume"]}");
        if ((sound?["emoji_name"] ?? sound?["emoji_id"]) is { } emoji)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | emoji {emoji}");
        }

        if (sound?["available"]?.GetValue<bool>() == false)
        {
            sb.Append(" | not available (needs more server boosts)");
        }

        if (sound?["user"]?["username"] is { } maker)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | by {maker}");
        }
    }

    /// <summary>Adds a sticker's tags, separated by commas.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="tags">The tags.</param>
    private static void AppendTags(StringBuilder sb, IReadOnlyList<string> tags)
    {
        for (var i = 0; i < tags.Count; i++)
        {
            sb.Append(i == 0 ? string.Empty : ", ").Append(tags[i]);
        }
    }
}
