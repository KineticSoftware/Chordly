using System.Globalization;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>The answers of the reads and searches that show messages: a channel's history, replies, pins and the hits of a server-wide search.</summary>
internal static class MessageListText
{
    /// <summary>How many messages after one are checked for replies to it.</summary>
    public const int ReplyScanDepth = 500;

    /// <summary>The answer while Discord has no search index for the server.</summary>
    public const string StillIndexing = "Discord is still building the search index for this server; try again in a few seconds.";

    /// <summary>The answer for an empty page. Discord gives one, and no error, to a bot that lacks the permission.</summary>
    public const string EmptyHistory = "**Retrieved 0 messages:** \nIn a server, Discord also answers this when the bot lacks Read Message History in the channel.";

    /// <summary>One page of a channel's history, newest first, read in place from Discord's answer.</summary>
    /// <param name="page">The page as Discord sent it.</param>
    /// <returns>The text.</returns>
    public static string History(JsonElement page)
    {
        if (page.GetArrayLength() == 0)
        {
            return EmptyHistory;
        }

        var inOrder = IsNewestFirst(page);
        var sb = StringBuilders.Rent();
        sb.Append("**Retrieved ").Append(page.GetArrayLength()).Append(" messages:** \n");
        var isFirst = true;
        if (inOrder)
        {
            foreach (var message in page.EnumerateArray())
            {
                AppendEntry(sb, message, ref isFirst);
            }
        }
        else
        {
            foreach (var message in page.EnumerateArray().OrderByDescending(IdOf))
            {
                AppendEntry(sb, message, ref isFirst);
            }
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The replies to a message among those posted after it, oldest first.</summary>
    /// <param name="scanned">The messages posted after it.</param>
    /// <param name="target">ID of the message.</param>
    /// <returns>The text.</returns>
    public static string Replies(List<RestMessage> scanned, MessageId target)
    {
        List<RestMessage> replies = [];
        foreach (var candidate in scanned)
        {
            // A forward and a pin notice refer to a message too, without being a reply to it.
            if (candidate.Type == MessageType.Reply && candidate.MessageReference?.MessageId == target.Value)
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

    /// <summary>Whether a page already has its newest message first, which is how Discord usually sends it.</summary>
    /// <param name="page">The page as Discord sent it.</param>
    /// <returns>True when it has.</returns>
    private static bool IsNewestFirst(JsonElement page)
    {
        var newer = ulong.MaxValue;
        foreach (var message in page.EnumerateArray())
        {
            var id = IdOf(message);
            if (id >= newer)
            {
                return false;
            }

            newer = id;
        }

        return true;
    }

    /// <summary>A message's ID.</summary>
    /// <param name="message">The message as Discord sent it.</param>
    /// <returns>The ID.</returns>
    private static ulong IdOf(JsonElement message) => message.GetProperty("id"u8).GetId();

    /// <summary>Adds one message of the history, on a line of its own, with the time NetCord shows: the one in its ID.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="message">The message as Discord sent it.</param>
    /// <param name="isFirst">Whether it is the first one; false afterwards.</param>
    private static void AppendEntry(StringBuilder sb, JsonElement message, ref bool isFirst)
    {
        if (!isFirst)
        {
            sb.Append('\n');
        }

        isFirst = false;
        MessageFormatter.AppendJson(sb, message, NetCord.Snowflake.Timestamp(IdOf(message)));
    }
}
