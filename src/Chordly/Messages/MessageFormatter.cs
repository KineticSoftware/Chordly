using System.Buffers;
using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Messages;

/// <summary>
/// Renders messages in a compact markdown shape. The text of a message is untrusted: it is
/// fenced with a backtick run longer than any run inside it, and names are cleaned, so a message cannot close its own fence
/// and pass off the rest as separate, genuine entries.
/// </summary>
internal static class MessageFormatter
{
    private const string DefaultFence = "```";

    private static readonly SearchValues<char> s_unsafeInName = SearchValues.Create("\r\n`");

    /// <summary>One message as a single list entry.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The text.</returns>
    public static string Format(RestMessage message)
    {
        var sb = StringBuilders.Rent();
        Append(sb, message);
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
    /// <summary>Adds one message: ID, author, time, text, then attachments, embeds, reactions and so on.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="message">The message.</param>
    public static void Append(StringBuilder sb, RestMessage message)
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

        if (message.Attachments.Count > 0)
        {
            sb.Append("\n  Attachments:");
            for (var i = 0; i < message.Attachments.Count; i++) // an index loop: foreach over the interface boxes an enumerator
            {
                var attachment = message.Attachments[i];
                sb.Append("\n    - (Attachment ID: ").Append(attachment.Id).Append(") `").Append(Name(attachment.FileName)).Append("` (");
                AppendSize(sb, attachment.Size);
                sb.Append(", ").Append(attachment.ContentType ?? "unknown").Append(") URL: ").Append(attachment.Url);
            }
        }
    }

    /// <summary>
    /// Adds one message from Discord's JSON, in the same shape as <see cref="Append"/>. The server-wide search is a raw request, so its
    /// hits are never turned into <see cref="RestMessage"/> objects.
    /// </summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="message">The message as Discord sent it.</param>
    public static void AppendJson(StringBuilder sb, System.Text.Json.Nodes.JsonNode message)
    {
        var author = message["author"];
        sb.Append("- (ID: ").Append((string?)message["id"]).Append(") **[").Append(Name((string?)author?["username"] ?? "unknown"))
            .Append("]** (Author ID: ").Append((string?)author?["id"]).Append(") `");
        if (DateTimeOffset.TryParse((string?)message["timestamp"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
        {
            AppendTimestamp(sb, when);
        }

        sb.Append('`');
        if ((int?)message["type"] == (int)MessageType.Reply && (string?)message["message_reference"]?["message_id"] is { } replied)
        {
            sb.Append(" [Reply to: ").Append(replied).Append(']');
        }

        sb.Append(": ");
        AppendFenced(sb, (string?)message["content"] ?? string.Empty);
        if (message["attachments"] is System.Text.Json.Nodes.JsonArray { Count: > 0 } attachments)
        {
            sb.Append("\n  Attachments:");
            foreach (var attachment in attachments)
            {
                sb.Append("\n    - (Attachment ID: ").Append((string?)attachment?["id"]).Append(") `").Append(Name((string?)attachment?["filename"] ?? "file")).Append("` (");
                AppendSize(sb, (long?)attachment?["size"] ?? 0);
                sb.Append(", ").Append((string?)attachment?["content_type"] ?? "unknown").Append(") URL: ").Append((string?)attachment?["url"]);
            }
        }
    }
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
                    span[i] = source[i] switch { '\r' or '\n' => ' ', '`' => '\'', var c => c };
                }
            });

    /// <summary>Writes <paramref name="text"/> inside a backtick fence that no run of backticks in the text can end.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="text">The text to fence.</param>
    internal static void AppendFenced(StringBuilder sb, string text)
    {
        var longest = LongestBacktickRun(text);
        var fence = longest < 3 ? DefaultFence : new string('`', longest + 1);

        // A backtick at either end would merge with the fence into a longer run, so pad that side with a space.
        sb.Append(fence);
        if (text.StartsWith('`'))
        {
            sb.Append(' ');
        }

        sb.Append(text);
        if (text.EndsWith('`'))
        {
            sb.Append(' ');
        }

        sb.Append(fence);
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
