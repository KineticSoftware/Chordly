using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Messages;

/// <summary>
/// Renders messages in a compact markdown shape. The text of a message is untrusted: it is
/// fenced with a backtick run longer than any run inside it, and names are cleaned, so a message cannot close its own fence
/// and pass off the rest as separate, genuine entries. A forwarded message has no text of its own: what was forwarded is in its snapshot,
/// which is shown under a label and does not name who wrote it, because Discord does not send that.
/// </summary>
internal static class MessageFormatter
{
    private const string ForwardedLabel = "\n  Forwarded message (original author unknown): ";

    private static readonly SearchValues<char> s_unsafeInName = SearchValues.Create("\r\n`");

    /// <summary>One message as a single list entry.</summary>
    /// <param name="message">The message.</param>
    /// <param name="full">Whether to show its embeds in full rather than cut as a list cuts them.</param>
    /// <returns>The text.</returns>
    public static string Format(RestMessage message, bool full = false)
    {
        var sb = StringBuilders.Rent();
        Append(sb, message, full);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Appends the messages one per entry, separated by a newline, in the order given.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="messages">The messages, in the order to show them.</param>
    public static void AppendAll(StringBuilder sb, IReadOnlyList<RestMessage> messages)
    {
        for (var i = 0; i < messages.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            Append(sb, messages[i]);
        }
    }

    // Direct appends and span formatting on purpose: an interpolated string handler boxes its arguments when the code is not
    // optimised (Debug builds, tests), and this runs once per message.
    /// <summary>
    /// Adds one message: ID, author, time and text, then its poll, attachments and embeds, then what it forwards with that message's attachments
    /// and embeds, and last its reactions.
    /// </summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="message">The message.</param>
    /// <param name="full">Whether to show its embeds in full rather than cut as a list cuts them.</param>
    public static void Append(StringBuilder sb, RestMessage message, bool full = false)
    {
        sb.Append("- (ID: ").Append(message.Id).Append(") **[").Append(Name(message.Author.Username))
            .Append("]** (Author ID: ").Append(message.Author.Id).Append(") `");
        AppendTimestamp(sb, message.CreatedAt);
        sb.Append('`');
        if (message.Type == MessageType.Reply && message.MessageReference?.MessageId is { } id)
        {
            sb.Append(" [Reply to: ").Append(id).Append(']');
        }

        sb.Append(": ");
        AppendFenced(sb, message.Content);
        PollText.Append(sb, message.Poll);
        AppendAttachments(sb, message.Attachments);
        EmbedText.Append(sb, message.Embeds, full);

        var snapshots = message.MessageSnapshots;
        for (var i = 0; i < snapshots.Count; i++)
        {
            sb.Append(ForwardedLabel);
            AppendFenced(sb, snapshots[i].Message.Content);
            AppendAttachments(sb, snapshots[i].Message.Attachments);
            EmbedText.Append(sb, snapshots[i].Message.Embeds, full);
        }

        ReactionText.Append(sb, message.Reactions);
    }

    /// <summary>Adds the files of a message.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="attachments">The files; an empty list adds nothing.</param>
    private static void AppendAttachments(StringBuilder sb, IReadOnlyList<Attachment> attachments)
    {
        if (attachments.Count == 0)
        {
            return;
        }

        sb.Append("\n  Attachments:");
        for (var i = 0; i < attachments.Count; i++) // an index loop: foreach over the interface boxes an enumerator
        {
            var attachment = attachments[i];
            sb.Append("\n    - (Attachment ID: ").Append(attachment.Id).Append(") `").Append(Name(attachment.FileName)).Append("` (");
            AppendSize(sb, attachment.Size);
            sb.Append(", ").Append(attachment.ContentType ?? "unknown").Append(") URL: ").Append(attachment.Url);
        }
    }

    /// <summary>
    /// Adds one message from Discord's JSON, in the same shape as <see cref="Append"/> gives a list. The history and the searches are read in
    /// place, so these are never turned into <see cref="RestMessage"/> objects, and their text goes to the builder without becoming strings.
    /// </summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="message">The message as Discord sent it.</param>
    /// <param name="sentAt">The time to show, or null for the one in the message's own <c>timestamp</c> field.</param>
    public static void AppendJson(StringBuilder sb, JsonElement message, DateTimeOffset? sentAt = null)
    {
        // Every text below is written here and used before the next one replaces it.
        var buffer = ArrayPool<char>.Shared.Rent(message.MaxTextLength());
        try
        {
            var author = message.Field("author"u8);
            sb.Append("- (ID: ").Append(TextOr(message.Field("id"u8), buffer, string.Empty)).Append(") **[");
            AppendName(sb, TextOr(author.Field("username"u8), buffer, "unknown"));
            sb.Append("]** (Author ID: ").Append(TextOr(author.Field("id"u8), buffer, string.Empty)).Append(") `");
            if (sentAt is { } when || DateTimeOffset.TryParse(TextOr(message.Field("timestamp"u8), buffer, string.Empty), CultureInfo.InvariantCulture, DateTimeStyles.None, out when))
            {
                AppendTimestamp(sb, when);
            }

            sb.Append('`');
            if (message.Field("type"u8) is var type && type.HasValue() && type.GetInt32() == (int)MessageType.Reply
                && message.Field("message_reference"u8).Field("message_id"u8).TryGetText(buffer, out var replied))
            {
                sb.Append(" [Reply to: ").Append(replied).Append(']');
            }

            sb.Append(": ");
            AppendFenced(sb, TextOr(message.Field("content"u8), buffer, string.Empty));
            PollText.AppendJson(sb, message.Field("poll"u8), buffer);
            AppendJsonAttachments(sb, message.Field("attachments"u8), buffer);
            EmbedText.AppendJson(sb, message.Field("embeds"u8), buffer);

            var snapshots = Snapshots(message);
            if (snapshots.ValueKind == JsonValueKind.Array)
            {
                foreach (var snapshot in snapshots.EnumerateArray())
                {
                    var forwarded = snapshot.Field("message"u8);
                    sb.Append(ForwardedLabel);
                    AppendFenced(sb, TextOr(forwarded.Field("content"u8), buffer, string.Empty));
                    AppendJsonAttachments(sb, forwarded.Field("attachments"u8), buffer);
                    EmbedText.AppendJson(sb, forwarded.Field("embeds"u8), buffer);
                }
            }

            ReactionText.AppendJson(sb, message.Field("reactions"u8), buffer);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// What a message from Discord's JSON forwards. Snapshots without a <c>message_reference</c> are not a forward, and NetCord drops them
    /// too.
    /// </summary>
    /// <param name="message">The message as Discord sent it.</param>
    /// <returns>The <c>message_snapshots</c> list, or an element without a value when nothing is forwarded.</returns>
    internal static JsonElement Snapshots(JsonElement message)
        => message.Field("message_reference"u8).HasValue() ? message.Field("message_snapshots"u8) : default;

    /// <summary>Adds the files of a message from Discord's JSON.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="attachments">The message's attachments; anything but a list with items adds nothing.</param>
    /// <param name="buffer">Room for any text of the message.</param>
    private static void AppendJsonAttachments(StringBuilder sb, JsonElement attachments, Span<char> buffer)
    {
        if (attachments.ValueKind != JsonValueKind.Array || attachments.GetArrayLength() == 0)
        {
            return;
        }

        sb.Append("\n  Attachments:");
        foreach (var attachment in attachments.EnumerateArray())
        {
            sb.Append("\n    - (Attachment ID: ").Append(TextOr(attachment.Field("id"u8), buffer, string.Empty)).Append(") `");
            AppendName(sb, TextOr(attachment.Field("filename"u8), buffer, "file"));
            sb.Append("` (");
            AppendSize(sb, attachment.Field("size"u8) is var size && size.HasValue() ? size.GetInt64() : 0);
            sb.Append(", ").Append(TextOr(attachment.Field("content_type"u8), buffer, "unknown"));
            sb.Append(") URL: ").Append(TextOr(attachment.Field("url"u8), buffer, string.Empty));
        }
    }

    /// <summary>The text of a JSON string, or other text when the field is missing or null.</summary>
    /// <param name="element">The field.</param>
    /// <param name="buffer">Where the text is written; it holds until the next text is written there.</param>
    /// <param name="otherwise">The text for a missing field.</param>
    /// <returns>The text.</returns>
    private static ReadOnlySpan<char> TextOr(JsonElement element, Span<char> buffer, string otherwise)
        => element.TryGetText(buffer, out var text) ? text : otherwise;

    /// <summary>Writes the timestamp in the round-trip format (<c>2026-12-15T12:00:00.0000000+00:00</c>) without building a string.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="value">The time.</param>
    internal static void AppendTimestamp(StringBuilder sb, DateTimeOffset value)
    {
        Span<char> buffer = stackalloc char[40];
        value.TryFormat(buffer, out var written, "O", CultureInfo.InvariantCulture);
        sb.Append(buffer[..written]);
    }

    /// <summary>Builds a jump link. REST messages carry no guild ID, so the caller supplies it (null for DMs).</summary>
    /// <param name="guildId">The server, or null for a direct message.</param>
    /// <param name="message">The message.</param>
    /// <returns>The link that opens the message in Discord.</returns>
    public static string JumpUrl(GuildId? guildId, RestMessage message)
        => $"https://discord.com/channels/{(guildId is { } id ? id.ToString(CultureInfo.InvariantCulture) : "@me")}/{message.ChannelId}/{message.Id}";

    /// <summary>A name that is safe to place inside bold or code markup: no line breaks, no backticks.</summary>
    /// <param name="value">The name to make safe.</param>
    /// <returns>The value, with line breaks and backticks replaced.</returns>
    internal static string Name(string value)
        => value.AsSpan().IndexOfAny(s_unsafeInName) < 0
            ? value
            : string.Create(value.Length, value, static (span, source) =>
            {
                for (var i = 0; i < span.Length; i++)
                {
                    span[i] = SafeInName(source[i]);
                }
            });

    /// <summary>Adds a name the way <see cref="Name"/> makes it safe, without a string for it.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="value">The name to make safe.</param>
    internal static void AppendName(StringBuilder sb, ReadOnlySpan<char> value)
    {
        while (value.IndexOfAny(s_unsafeInName) is var at and >= 0)
        {
            sb.Append(value[..at]).Append(SafeInName(value[at]));
            value = value[(at + 1)..];
        }

        sb.Append(value);
    }

    /// <summary>What stands for one character of a name.</summary>
    /// <param name="c">The character.</param>
    /// <returns>A space for a line break, an apostrophe for a backtick, or the character itself.</returns>
    private static char SafeInName(char c) => c switch { '\r' or '\n' => ' ', '`' => '\'', _ => c };

    /// <summary>
    /// Writes <paramref name="text"/> as code: between single backticks when it is one line without any, else fenced. For short texts that
    /// come many to a message, where each backtick saved is six bytes less on the wire.
    /// </summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="text">The text, not empty.</param>
    internal static void AppendCode(StringBuilder sb, ReadOnlySpan<char> text)
    {
        if (text.IndexOfAny(s_unsafeInName) < 0)
        {
            sb.Append('`').Append(text).Append('`');
        }
        else
        {
            AppendFenced(sb, text);
        }
    }

    /// <summary>Writes <paramref name="text"/> inside a backtick fence that no run of backticks in the text can end.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="text">The text to fence.</param>
    internal static void AppendFenced(StringBuilder sb, ReadOnlySpan<char> text)
    {
        var longest = LongestBacktickRun(text);
        var fence = longest < 3 ? 3 : longest + 1;

        // A backtick at either end would merge with the fence into a longer run, so pad that side with a space. With no text at all
        // the two fences would merge into one run of six, which a fence of six further on would pair with.
        sb.Append('`', fence);
        if (text.IsEmpty || text.StartsWith('`'))
        {
            sb.Append(' ');
        }

        sb.Append(text);
        if (text.EndsWith('`'))
        {
            sb.Append(' ');
        }

        sb.Append('`', fence);
    }

    /// <summary>The length of the longest run of backticks in the text.</summary>
    /// <param name="text">The text to search.</param>
    /// <returns>The length, 0 when there are none.</returns>
    private static int LongestBacktickRun(ReadOnlySpan<char> text)
    {
        int longest = 0, run = 0;
        foreach (var c in text)
        {
            if (c == '`')
            {
                run++;
                longest = Math.Max(longest, run);
            }
            else
            {
                run = 0;
            }
        }

        return longest;
    }

    /// <summary>Writes a size such as <c>512 B</c> or <c>2.0 KB</c> straight into the builder, without a string of its own.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="bytes">The size in bytes.</param>
    internal static void AppendSize(StringBuilder sb, long bytes)
    {
        if (bytes < 1024)
        {
            sb.Append(bytes).Append(" B");
            return;
        }

        var (value, unit) = bytes switch
        {
            < 1024 * 1024 => (bytes / 1024.0, " KB"),
            < 1024L * 1024 * 1024 => (bytes / (1024.0 * 1024), " MB"),
            _ => (bytes / (1024.0 * 1024 * 1024), " GB"),
        };

        Span<char> buffer = stackalloc char[24];
        value.TryFormat(buffer, out var written, "F1", CultureInfo.InvariantCulture);
        sb.Append(buffer[..written]).Append(unit);
    }
}
