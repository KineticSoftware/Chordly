using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord;

namespace Chordly.Channels;

/// <summary>Threads and forum posts as text.</summary>
internal static class ThreadText
{
    /// <summary>What <c>create_thread</c> says.</summary>
    /// <param name="thread">The thread or post that was created.</param>
    /// <param name="guildId">ID of the server, for the link.</param>
    /// <returns>The text.</returns>
    public static string Created(GuildThread thread, GuildId guildId)
        => $"Created {(thread is ForumGuildThread ? "forum post" : "thread")}: **{thread.Name}** (ID: {thread.Id.ToString(CultureInfo.InvariantCulture)})\n"
            + $"Jump URL: https://discord.com/channels/{guildId.ToString(CultureInfo.InvariantCulture)}/{thread.Id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The threads listed, each with the name of its channel when the whole server was listed.</summary>
    /// <param name="listing">What was read.</param>
    /// <param name="status">The kind of threads listed.</param>
    /// <param name="guildId">ID of the server, for the links.</param>
    /// <returns>The text.</returns>
    public static string List(ThreadListing listing, string status, GuildId guildId)
    {
        var (scope, threads, channelNames) = listing;
        if (threads.Count == 0)
        {
            return $"No {status} threads found in {scope}.";
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $"Retrieved {threads.Count} {status} threads in {scope}:");
        foreach (var thread in threads)
        {
            sb.Append('\n');
            AppendBlock(sb, thread, guildId);
            if (channelNames.TryGetValue(thread.ParentId, out var channel))
            {
                sb.Append("\n  • Channel: #").Append(channel);
            }
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Adds one thread as a multi-line list entry: name, ID, archive and lock state, creation time, message count and link.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="thread">The thread.</param>
    /// <param name="guildId">ID of the server, for the link.</param>
    private static void AppendBlock(StringBuilder sb, GuildThread thread, GuildId guildId)
    {
        sb.Append(CultureInfo.InvariantCulture, $"- **{thread.Name}** (ID: {thread.Id})\n");
        sb.Append(CultureInfo.InvariantCulture, $"  • Archived: {thread.Metadata.Archived}\n");
        sb.Append(CultureInfo.InvariantCulture, $"  • Locked: {thread.Metadata.Locked}\n");
        sb.Append(CultureInfo.InvariantCulture, $"  • Created: {thread.Metadata.CreateTimestamp:u}\n");
        sb.Append(CultureInfo.InvariantCulture, $"  • Messages: {thread.MessageCount}\n");
        if (thread is PublicGuildThread { AppliedTags: { Count: > 0 } tags })
        {
            sb.Append("  • Tags: ").AppendJoin(", ", tags).Append('\n');
        }

        sb.Append(CultureInfo.InvariantCulture, $"  • Jump URL: https://discord.com/channels/{guildId}/{thread.Id}");
    }
}
