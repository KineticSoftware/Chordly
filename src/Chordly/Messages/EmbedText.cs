using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord;

namespace Chordly.Messages;

/// <summary>
/// The embeds of a message: title, author, link, text, fields and footer. They are as untrusted as a message's text and are fenced the same way. A list of
/// messages cuts long parts and shows only the first embeds, so that they cannot swamp a page; a part that was cut is followed by <c>…</c>.
/// One message shown on its own has all of it, and the addresses of the pictures. An embed with none of these is left out: in a list, that is
/// one that holds only a picture or a video.
/// </summary>
internal static class EmbedText
{
    /// <summary>How much of a title, link or description a list shows.</summary>
    internal const int ListedText = 300;

    /// <summary>How much of an author's name, a footer, or a field's name or value a list shows.</summary>
    internal const int ListedFieldText = 100;

    /// <summary>How many fields of an embed a list shows.</summary>
    internal const int ListedFields = 5;

    /// <summary>How many embeds of a message a list shows.</summary>
    internal const int ListedEmbeds = 3;

    /// <summary>Adds the embeds of a message.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="embeds">The embeds; an empty list adds nothing.</param>
    /// <param name="full">Whether to add every field and all of every text, for one message shown on its own.</param>
    public static void Append(StringBuilder sb, IReadOnlyList<Embed> embeds, bool full)
    {
        int written = 0, leftOut = 0;
        for (var i = 0; i < embeds.Count; i++) // index loops: foreach over an interface boxes an enumerator
        {
            var embed = embeds[i];
            var fields = embed.Fields;
            var author = embed.Author?.Name;
            var footer = embed.Footer?.Text;
            var image = full ? embed.Image?.Url : null;
            var thumbnail = full ? embed.Thumbnail?.Url : null;
            if (string.IsNullOrEmpty(embed.Title) && string.IsNullOrEmpty(embed.Description) && fields.Count == 0
                && string.IsNullOrEmpty(author) && string.IsNullOrEmpty(footer) && string.IsNullOrEmpty(image) && string.IsNullOrEmpty(thumbnail))
            {
                continue;
            }

            if (!full && written == ListedEmbeds)
            {
                leftOut++;
                continue;
            }

            written++;
            var limit = full ? int.MaxValue : ListedText;
            var shortLimit = full ? int.MaxValue : ListedFieldText;
            AppendTitle(sb, embed.Title, limit);
            AppendPart(sb, "\n    Author: ", author, shortLimit);
            AppendLink(sb, "\n    URL: ", embed.Url, limit);
            AppendPart(sb, "\n    Description: ", embed.Description, limit);

            var shown = full ? fields.Count : Math.Min(fields.Count, ListedFields);
            for (var j = 0; j < shown; j++)
            {
                AppendPart(sb, "\n    Field ", fields[j].Name, shortLimit);
                AppendPart(sb, ": ", fields[j].Value, shortLimit);
            }

            AppendLeftOut(sb, "\n    +", fields.Count - shown, " more fields");
            AppendPart(sb, "\n    Footer: ", footer, shortLimit);
            AppendLink(sb, "\n    Image: ", image, limit);
            AppendLink(sb, "\n    Thumbnail: ", thumbnail, limit);
        }

        AppendLeftOut(sb, "\n  +", leftOut, " more embeds");
    }

    /// <summary>Adds the embeds of a message from Discord's JSON, cut as a list cuts them.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="embeds">The message's embeds; anything but a list adds nothing.</param>
    /// <param name="buffer">Room for any text of the message.</param>
    public static void AppendJson(StringBuilder sb, JsonElement embeds, Span<char> buffer)
    {
        if (embeds.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        int written = 0, leftOut = 0;
        foreach (var embed in embeds.EnumerateArray())
        {
            var title = embed.Field("title"u8);
            var description = embed.Field("description"u8);
            var fields = embed.Field("fields"u8);
            var author = embed.Field("author"u8).Field("name"u8);
            var footer = embed.Field("footer"u8).Field("text"u8);
            var count = fields.ValueKind == JsonValueKind.Array ? fields.GetArrayLength() : 0;
            if (IsEmpty(title) && IsEmpty(description) && count == 0 && IsEmpty(author) && IsEmpty(footer))
            {
                continue;
            }

            if (written == ListedEmbeds)
            {
                leftOut++;
                continue;
            }

            written++;

            // Every text is read into the same buffer and written before the next one is read.
            AppendTitle(sb, Text(title, buffer), ListedText);
            AppendPart(sb, "\n    Author: ", Text(author, buffer), ListedFieldText);
            AppendLink(sb, "\n    URL: ", Text(embed.Field("url"u8), buffer), ListedText);
            AppendPart(sb, "\n    Description: ", Text(description, buffer), ListedText);

            var shown = Math.Min(count, ListedFields);
            for (var i = 0; i < shown; i++)
            {
                AppendPart(sb, "\n    Field ", Text(fields[i].Field("name"u8), buffer), ListedFieldText);
                AppendPart(sb, ": ", Text(fields[i].Field("value"u8), buffer), ListedFieldText);
            }

            AppendLeftOut(sb, "\n    +", count - shown, " more fields");
            AppendPart(sb, "\n    Footer: ", Text(footer, buffer), ListedFieldText);
        }

        AppendLeftOut(sb, "\n  +", leftOut, " more embeds");
    }

    /// <summary>Whether a text field of the JSON has nothing to show.</summary>
    /// <param name="element">The field.</param>
    /// <returns>True when it is missing, null or <c>""</c>.</returns>
    private static bool IsEmpty(JsonElement element) => !element.HasValue() || element.ValueEquals(ReadOnlySpan<byte>.Empty);

    /// <summary>The text of a JSON string.</summary>
    /// <param name="element">The string, or a missing field or <c>null</c>, which has no text.</param>
    /// <param name="buffer">Where the text is written; it holds until the next text is written there.</param>
    /// <returns>The text.</returns>
    private static ReadOnlySpan<char> Text(JsonElement element, Span<char> buffer) => element.TryGetText(buffer, out var text) ? text : default;

    /// <summary>Starts an embed, with its title when it has one.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="title">The title, or nothing.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendTitle(StringBuilder sb, ReadOnlySpan<char> title, int limit)
    {
        sb.Append("\n  Embed:");
        if (!title.IsEmpty)
        {
            sb.Append(' ');
            AppendCutFenced(sb, title, limit);
        }
    }

    /// <summary>Adds an address: what an embed links to, or one of its pictures.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="label">The line's start.</param>
    /// <param name="url">The address, or nothing, which adds no line.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendLink(StringBuilder sb, string label, ReadOnlySpan<char> url, int limit)
    {
        if (url.IsEmpty)
        {
            return;
        }

        sb.Append(label);
        var shown = Cut(url, limit);
        MessageFormatter.AppendName(sb, shown);
        if (shown.Length < url.Length)
        {
            sb.Append('…');
        }
    }

    /// <summary>Adds one text of an embed in its fence.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="label">What goes before the fence.</param>
    /// <param name="text">The text, or nothing, which adds nothing.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendPart(StringBuilder sb, string label, ReadOnlySpan<char> text, int limit)
    {
        if (!text.IsEmpty)
        {
            sb.Append(label);
            AppendCutFenced(sb, text, limit);
        }
    }

    /// <summary>Says how many fields or embeds a list did not show.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="start">The line's start.</param>
    /// <param name="count">How many; 0 adds nothing.</param>
    /// <param name="what">What they are.</param>
    private static void AppendLeftOut(StringBuilder sb, string start, int count, string what)
    {
        if (count > 0)
        {
            sb.Append(start).Append(count).Append(what);
        }
    }

    /// <summary>Adds text in a fence, cut to a length, with <c>…</c> after the fence when it was cut.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="text">The text.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendCutFenced(StringBuilder sb, ReadOnlySpan<char> text, int limit)
    {
        var shown = Cut(text, limit);
        MessageFormatter.AppendFenced(sb, shown);
        if (shown.Length < text.Length)
        {
            sb.Append('…');
        }
    }

    /// <summary>The start of a text, never half of an emoji or another character that takes two.</summary>
    /// <param name="text">The text.</param>
    /// <param name="limit">The most characters to keep, at least 1.</param>
    /// <returns>All of it when it is short enough, else its start.</returns>
    private static ReadOnlySpan<char> Cut(ReadOnlySpan<char> text, int limit)
        => text.Length <= limit ? text : text[..(char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)];
}
