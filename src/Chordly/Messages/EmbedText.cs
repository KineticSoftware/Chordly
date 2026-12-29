using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord;

namespace Chordly.Messages;

/// <summary>
/// The embeds of a message: title, link, text and fields. They are as untrusted as a message's text and are fenced the same way. A list of
/// messages cuts long parts, so that a few embeds cannot swamp a page; a part that was cut is followed by <c>…</c>. An embed with no title,
/// text or fields is only the preview of a picture or a video and is left out.
/// </summary>
internal static class EmbedText
{
    /// <summary>How much of a title, link or description a list shows.</summary>
    internal const int ListedText = 300;

    /// <summary>How much of a field's name or value a list shows.</summary>
    internal const int ListedFieldText = 100;

    /// <summary>How many fields of an embed a list shows.</summary>
    internal const int ListedFields = 5;

    /// <summary>Adds the embeds of a message.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="embeds">The embeds; an empty list adds nothing.</param>
    /// <param name="full">Whether to add every field and all of every text, for one message shown on its own.</param>
    public static void Append(StringBuilder sb, IReadOnlyList<Embed> embeds, bool full)
    {
        for (var i = 0; i < embeds.Count; i++) // index loops: foreach over an interface boxes an enumerator
        {
            var embed = embeds[i];
            var fields = embed.Fields;
            if (string.IsNullOrEmpty(embed.Title) && string.IsNullOrEmpty(embed.Description) && fields.Count == 0)
            {
                continue;
            }

            var limit = full ? int.MaxValue : ListedText;
            AppendTitle(sb, embed.Title, limit);
            AppendLink(sb, embed.Url, limit);
            AppendDescription(sb, embed.Description, limit);

            var shown = full ? fields.Count : Math.Min(fields.Count, ListedFields);
            for (var j = 0; j < shown; j++)
            {
                AppendFieldName(sb, fields[j].Name, full ? int.MaxValue : ListedFieldText);
                AppendFieldValue(sb, fields[j].Value, full ? int.MaxValue : ListedFieldText);
            }

            AppendLeftOut(sb, fields.Count - shown);
        }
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

        foreach (var embed in embeds.EnumerateArray())
        {
            var title = embed.Field("title"u8);
            var description = embed.Field("description"u8);
            var fields = embed.Field("fields"u8);
            var count = fields.ValueKind == JsonValueKind.Array ? fields.GetArrayLength() : 0;
            if (IsEmpty(title) && IsEmpty(description) && count == 0)
            {
                continue;
            }

            // Every text is read into the same buffer and written before the next one is read.
            AppendTitle(sb, Text(title, buffer), ListedText);
            AppendLink(sb, Text(embed.Field("url"u8), buffer), ListedText);
            AppendDescription(sb, Text(description, buffer), ListedText);

            var shown = Math.Min(count, ListedFields);
            for (var i = 0; i < shown; i++)
            {
                AppendFieldName(sb, Text(fields[i].Field("name"u8), buffer), ListedFieldText);
                AppendFieldValue(sb, Text(fields[i].Field("value"u8), buffer), ListedFieldText);
            }

            AppendLeftOut(sb, count - shown);
        }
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

    /// <summary>Adds what an embed links to.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="url">The link, or nothing.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendLink(StringBuilder sb, ReadOnlySpan<char> url, int limit)
    {
        if (url.IsEmpty)
        {
            return;
        }

        sb.Append("\n    URL: ");
        var shown = Cut(url, limit);
        MessageFormatter.AppendName(sb, shown);
        if (shown.Length < url.Length)
        {
            sb.Append('…');
        }
    }

    /// <summary>Adds the text of an embed.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="description">The text, or nothing.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendDescription(StringBuilder sb, ReadOnlySpan<char> description, int limit)
    {
        if (!description.IsEmpty)
        {
            sb.Append("\n    Description: ");
            AppendCutFenced(sb, description, limit);
        }
    }

    /// <summary>Starts a field with its name.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="name">The name.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendFieldName(StringBuilder sb, ReadOnlySpan<char> name, int limit)
    {
        sb.Append("\n    Field ");
        AppendCutFenced(sb, name, limit);
    }

    /// <summary>Ends a field with its value.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="value">The value.</param>
    /// <param name="limit">How many characters of it to show.</param>
    private static void AppendFieldValue(StringBuilder sb, ReadOnlySpan<char> value, int limit)
    {
        sb.Append(": ");
        AppendCutFenced(sb, value, limit);
    }

    /// <summary>Says how many fields a list did not show.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="count">How many; 0 adds nothing.</param>
    private static void AppendLeftOut(StringBuilder sb, int count)
    {
        if (count > 0)
        {
            sb.Append("\n    +").Append(count).Append(" more fields");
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
