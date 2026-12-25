using System.Globalization;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>The answers of the reads and searches that pick messages out: replies, pins and matches.</summary>
internal static class MessageListText
{
    /// <summary>How many messages after one are checked for replies to it.</summary>
    public const int ReplyScanDepth = 500;

    /// <summary>The answer while Discord has no search index for the server.</summary>
    public const string StillIndexing = "Discord is still building the search index for this server; try again in a few seconds.";

    /// <summary>The replies to a message among those posted after it, oldest first.</summary>
    /// <param name="scanned">The messages posted after it.</param>
    /// <param name="target">ID of the message.</param>
    /// <returns>The text.</returns>
    public static string Replies(List<RestMessage> scanned, MessageId target)
    {
        List<RestMessage> replies = [];
        foreach (var candidate in scanned)
        {
            if (candidate.MessageReference?.MessageId == target.Value)
            {
                replies.Add(candidate);
            }
        }

        replies.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        if (replies.Count == 0)
        {
            return $"No replies to message {target.ToString(CultureInfo.InvariantCulture)} found in the {scanned.Count.ToString(CultureInfo.InvariantCulture)} messages scanned after it. Discord has no replies lookup, so only the {ReplyScanDepth} messages after it are checked.";
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $"**Found {replies.Count} replies (scanned {scanned.Count} messages):** \n");
        MessageFormatter.AppendAll(sb, replies);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The pinned messages of a channel.</summary>
    /// <param name="pins">The pins; at least one.</param>
    /// <returns>The text.</returns>
    public static string Pins(List<MessagePin> pins)
    {
        var messages = new RestMessage[pins.Count];
        for (var i = 0; i < messages.Length; i++)
        {
            messages[i] = pins[i].Message;
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $"**{pins.Count} pinned messages:** \n");
        MessageFormatter.AppendAll(sb, messages);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The messages of a channel scan that contain the text, ignoring case.</summary>
    /// <param name="scanned">The messages scanned.</param>
    /// <param name="searchText">The text looked for.</param>
    /// <returns>The text.</returns>
    public static string Matches(List<RestMessage> scanned, string searchText)
    {
        List<RestMessage> matches = [];
        foreach (var candidate in scanned)
        {
            if (candidate.Content.Contains(searchText, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(candidate);
            }
        }

        if (matches.Count == 0)
        {
            return $"No messages containing '{searchText}' in the {scanned.Count.ToString(CultureInfo.InvariantCulture)} most recent messages.";
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $"**Found {matches.Count} matching messages (scanned {scanned.Count}):** \n");
        MessageFormatter.AppendAll(sb, matches);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The hits of a server-wide search.</summary>
    /// <param name="page">What was found.</param>
    /// <param name="searchText">The text looked for, or null when only filters were given.</param>
    /// <param name="offset">How many hits were skipped.</param>
    /// <returns>The text.</returns>
    public static string Found(SearchPage page, string? searchText, int offset)
    {
        if (page.Messages.Count == 0)
        {
            return string.IsNullOrWhiteSpace(searchText) ? "No messages found for those filters." : $"No messages found for '{searchText}'.";
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $"**Found {page.Messages.Count} messages");
        if (page.Total is { } total && total > page.Messages.Count + offset)
        {
            sb.Append(CultureInfo.InvariantCulture, $" (Discord counts {total} in all)");
        }

        sb.Append(":** \n");
        for (var i = 0; i < page.Messages.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            MessageFormatter.AppendJson(sb, page.Messages[i]);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }
}
