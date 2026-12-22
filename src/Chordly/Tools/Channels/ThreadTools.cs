using Chordly.Channels;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Messages;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Channels;

/// <summary>Threads and forum posts: start, list and search them, and add or remove their members.</summary>
[McpServerToolType]
[ToolGroup("Channels")]
public sealed class ThreadTools(RestClient rest, GuildResolver guilds)
{
    private const int MaxArchived = 100;
    private const int MaxSearch = 25;
    private const int MaxSearchWords = 100;
    private const int MaxTitleLength = 100;

    /// <summary>
    /// Start a thread. In a forum or media channel this creates a post and needs content (its first message). In a text or announcement
    /// channel give messageId to start the thread from that message, or leave it out for a standalone thread (public by default, or
    /// private). The new thread's ID can be used as channelId in send_message and read_messages
    /// </summary>
    /// <param name="channelId">Parent channel ID (text, announcement, forum or media)</param>
    /// <param name="name">Thread or post title (at most 100 characters)</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="content">Forum post: content of the first message</param>
    /// <param name="tagIds">Forum post: comma-separated tag IDs to apply</param>
    /// <param name="messageId">Text channel: start the thread from this message</param>
    /// <param name="visibility">Text channel, standalone thread: 'public' (default) or 'private'</param>
    /// <param name="autoArchiveMinutes">Minutes of inactivity before it archives: 60, 1440, 4320 or 10080</param>
    /// <param name="invitable">Private thread: whether members can add others</param>
    /// <param name="slowmode">Seconds a member must wait between messages (0 to 21600; 0 turns slowmode off)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "create_thread", Title = "Create thread or forum post", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.CreatePublicThreads | Permissions.CreatePrivateThreads | Permissions.SendMessages,
        When = "Create Public Threads for a thread in a text or announcement channel, Create Private Threads for a private one, Send Messages for a forum post (Create Public Threads is not needed there)")]
    [Description("Start a thread. In a forum or media channel this creates a post and needs content (its first message). In a text or announcement channel give messageId to start the thread from that message, or leave it out for a standalone thread (public by default, or private). " +
        "The new thread's ID can be used as channelId in send_message and read_messages")]
    public async Task<string> CreateThread(
        [Description("Parent channel ID (text, announcement, forum or media)")] string channelId,
        [Description("Thread or post title (at most 100 characters)")] string name,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Forum post: content of the first message")] string? content = null,
        [Description("Forum post: comma-separated tag IDs to apply")] string? tagIds = null,
        [Description("Text channel: start the thread from this message")] string? messageId = null,
        [Description("Text channel, standalone thread: 'public' (default) or 'private'")] string? visibility = null,
        [Description("Minutes of inactivity before it archives: 60, 1440, 4320 or 10080")] int? autoArchiveMinutes = null,
        [Description("Private thread: whether members can add others")] bool? invitable = null,
        [Description("Seconds a member must wait between messages (0 to 21600; 0 turns slowmode off)")] int? slowmode = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        ToolArguments.RequireText(name, nameof(name));
        var title = name.Trim();
        if (title.Length > MaxTitleLength)
        {
            throw new McpException($"name is {title.Length} characters; Discord allows at most {MaxTitleLength}.");
        }

        var message = SnowflakeParser.Optional(messageId, nameof(messageId));
        ToolArguments.OptionalRange(slowmode, 0, 21600, nameof(slowmode));
        var archive = autoArchiveMinutes is { } minutes ? ParseArchive(minutes) : (ThreadArchiveDuration?)null;
        var tags = tagIds is null ? null : ChannelTools.ParseTags(tagIds);
        var kind = (visibility ?? "public").Trim().ToLowerInvariant() switch
        {
            "public" => ChannelType.PublicGuildThread,
            "private" => ChannelType.PrivateGuildThread,
            _ => throw new McpException("visibility must be 'public' or 'private'."),
        };

        if (content is not null)
        {
            ToolArguments.RequireMessageLength(content, nameof(content));
        }

        var thread = await DiscordErrors.RunAsync(async () =>
        {
            var parent = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            if (parent is ForumGuildChannel forum)
            {
                if (string.IsNullOrWhiteSpace(content))
                {
                    throw new McpException("content is required: a forum or media post starts with a message.");
                }

                if (message is not null)
                {
                    throw new McpException("messageId only applies to text and announcement channels.");
                }

                if (tags is { Count: > 0 })
                {
                    ChannelTools.RequireKnownTags(forum, tags);
                }

                return (GuildThread)await rest.CreateForumGuildThreadAsync(
                    channel,
                    new ForumGuildThreadProperties(title, new ForumGuildThreadMessageProperties { Content = content, AllowedMentions = Mentions.UsersOnly() })
                    {
                        AppliedTags = tags is { Count: > 0 } ? tags : null,
                        AutoArchiveDuration = archive,
                        Slowmode = slowmode,
                    },
                    ToolArguments.Reason(reason),
                    cancellationToken);
            }

            if (parent is not TextGuildChannel or VoiceGuildChannel or GuildThread)
            {
                throw new McpException($"Channel {channel} ({ChannelDescriptions.TypeName(parent)}) cannot contain threads.");
            }

            if (content is not null || tags is not null)
            {
                throw new McpException("content and tagIds only apply to a forum or media channel.");
            }

            return message is { } from
                ? await rest.CreateGuildThreadAsync(channel, from, new GuildThreadFromMessageProperties(title) { AutoArchiveDuration = archive, Slowmode = slowmode }, ToolArguments.Reason(reason), cancellationToken)
                : await rest.CreateGuildThreadAsync(channel, new GuildThreadProperties(title) { ChannelType = kind, AutoArchiveDuration = archive, Slowmode = slowmode, Invitable = invitable }, ToolArguments.Reason(reason), cancellationToken);
        });

        return $"Created {(thread is ForumGuildThread ? "forum post" : "thread")}: **{thread.Name}** (ID: {thread.Id.ToString(CultureInfo.InvariantCulture)})\n"
            + $"Jump URL: https://discord.com/channels/{guild.ToString(CultureInfo.InvariantCulture)}/{thread.Id.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// List threads and forum posts. 'active' (the default) lists the server's active threads, or those of one channel when channelId is
    /// given. 'archived' lists up to 100 recent archived public threads of a channel and 'private' its archived private threads; both
    /// need channelId. To search a forum's posts give channelId and any of search (words in the title), tagIds, tagSetting, sortBy,
    /// sortOrder, minId, maxId or offset
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="channelId">Parent channel ID (text, announcement, forum or media)</param>
    /// <param name="status">active (default), archived or private</param>
    /// <param name="search">Search a forum or media channel: words in the post title</param>
    /// <param name="tagIds">Search: comma-separated tag IDs the post must have</param>
    /// <param name="sortBy">Search: relevance (default with search), creation_time, last_message_time or archive_time</param>
    /// <param name="limit">Search: how many posts to return (1-25, default 25)</param>
    /// <param name="tagSetting">Search: whether a post needs all of the tags (default) or any of them</param>
    /// <param name="sortOrder">Search: asc (oldest first) or desc (newest first, the default)</param>
    /// <param name="minId">Search: only posts after this ID</param>
    /// <param name="maxId">Search: only posts before this ID</param>
    /// <param name="offset">Search: skip this many posts (0-9975)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "list_threads", Title = "List threads", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.ReadMessageHistory | Permissions.ManageThreads, When = "Read Message History for archived threads; Manage Threads for private archived threads")]
    [Description("List threads and forum posts. 'active' (the default) lists the server's active threads, or those of one channel when channelId is given. " +
        "'archived' lists up to 100 recent archived public threads of a channel and 'private' its archived private threads; both need channelId. " +
        "To search a forum's posts give channelId and any of search (words in the title), tagIds with tagSetting, sortBy with sortOrder, minId, maxId or offset")]
    public async Task<string> ListThreads(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Parent channel ID (text, announcement, forum or media)")] string? channelId = null,
        [Description("active (default), archived or private")] string? status = null,
        [Description("Search a forum or media channel: words in the post title")] string? search = null,
        [Description("Search: comma-separated tag IDs the post must have")] string? tagIds = null,
        [Description("Search: relevance (default with search), creation_time, last_message_time or archive_time")] string? sortBy = null,
        [Description("Search: how many posts to return (1-25, default 25)")] int limit = MaxSearch,
        [Description("Search: whether a post needs all of the tags (default) or any of them")] string? tagSetting = null,
        [Description("Search: asc (oldest first) or desc (newest first, the default)")] string? sortOrder = null,
        [Description("Search: only posts after this ID")] string? minId = null,
        [Description("Search: only posts before this ID")] string? maxId = null,
        [Description("Search: skip this many posts (0-9975)")] int? offset = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Optional(channelId, nameof(channelId));
        if (search is not null || tagIds is not null || sortBy is not null || tagSetting is not null || sortOrder is not null || minId is not null || maxId is not null || offset is not null)
        {
            return await SearchAsync(guild, channel, status, new ThreadSearch(search, tagIds, sortBy, tagSetting, sortOrder, minId, maxId, offset, limit), cancellationToken);
        }

        var which = (status ?? "active").Trim().ToLowerInvariant();
        if (which is not ("active" or "archived" or "private"))
        {
            throw new McpException("status must be active, archived or private.");
        }

        if (which != "active" && channel is null)
        {
            throw new McpException($"channelId is required to list {which} threads.");
        }

        var (scope, threads, names) = await DiscordErrors.RunAsync(async () =>
        {
            IGuildChannel? parent = null;
            if (channel is { } id)
            {
                parent = await ChannelDescriptions.GetInGuildAsync(rest, guild, id, cancellationToken);
                if (parent is not (TextGuildChannel or ForumGuildChannel) || parent is VoiceGuildChannel or GuildThread)
                {
                    throw new McpException($"Channel {id} cannot contain threads.");
                }
            }

            List<GuildThread> found;
            if (which == "active")
            {
                var active = await rest.GetActiveGuildThreadsAsync(guild, cancellationToken: cancellationToken);
                found = [.. active.Where(t => channel is null || t.ParentId == channel)];
            }
            else
            {
                IAsyncEnumerable<GuildThread> source = which switch
                {
                    "archived" => rest.GetPublicArchivedGuildThreadsAsync(channel!.Value),
                    _ => rest.GetPrivateArchivedGuildThreadsAsync(channel!.Value),
                };
                found = await source.Take(MaxArchived).ToListAsync(cancellationToken);
            }

            Dictionary<ulong, string> parents = [];
            if (channel is null && found.Count > 0)
            {
                foreach (var c in await rest.GetGuildChannelsAsync(guild, cancellationToken: cancellationToken))
                {
                    parents[c.Id] = c.Name;
                }
            }

            return (parent is null ? "the server" : $"#{parent.Name}", found, parents);
        });

        if (threads.Count == 0)
        {
            return $"No {which} threads found in {scope}.";
        }

        return $"Retrieved {threads.Count.ToString(CultureInfo.InvariantCulture)} {which} threads in {scope}:\n"
            + string.Join('\n', threads.Select(t => Block(t, guild) + (names.TryGetValue(t.ParentId, out var parentName) ? $"\n  • Channel: #{parentName}" : string.Empty)));
    }

    /// <summary>Searches the posts of a forum or media channel by title words, tags and sort order.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">ID of the forum or media channel, or null (which is refused).</param>
    /// <param name="status">The status argument, which does not combine with a search.</param>
    /// <param name="find">What to search for.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model: the posts found, or when to try again while Discord builds its index.</returns>
    private async Task<string> SearchAsync(ulong guild, ulong? channel, string? status, ThreadSearch find, CancellationToken cancellationToken)
    {
        var (search, tagIds, sortBy, tagSetting, sortOrder, minId, maxId, offset, limit) = find;
        if (status is not null)
        {
            throw new McpException("status does not combine with the search options (search, tagIds, tagSetting, sortBy, sortOrder, minId, maxId, offset).");
        }

        if (channel is not { } forumId)
        {
            throw new McpException("channelId (a forum or media channel) is required to search its posts.");
        }

        ToolArguments.Range(limit, 1, MaxSearch, nameof(limit));
        var tags = tagIds is null ? [] : ChannelTools.ParseTags(tagIds);
        var sort = sortBy is null
            ? null
            : ToolArguments.Choice(sortBy, nameof(sortBy), ("relevance", "relevance"), ("creation_time", "creation_time"), ("last_message_time", "last_message_time"), ("archive_time", "archive_time"));
        if (search is { Length: > MaxSearchWords })
        {
            throw new McpException($"search can be at most {MaxSearchWords} characters.");
        }

        var query = new StringBuilder("?limit=").Append(limit.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Append("&name=").Append(Uri.EscapeDataString(search.Trim()));
        }

        foreach (var tag in tags)
        {
            query.Append("&tag=").Append(tag.ToString(CultureInfo.InvariantCulture));
        }

        var setting = tagSetting is null
            ? null
            : ToolArguments.Choice(tagSetting, nameof(tagSetting), ("all", "match_all"), ("match_all", "match_all"), ("any", "match_some"), ("some", "match_some"), ("match_some", "match_some"));
        if (setting is not null || tags.Count > 1)
        {
            query.Append("&tag_setting=").Append(setting ?? "match_all");
        }

        if (sort is not null)
        {
            query.Append("&sort_by=").Append(sort);
        }

        if (sortOrder is not null)
        {
            query.Append("&sort_order=").Append(ToolArguments.Choice(sortOrder, nameof(sortOrder), ("asc", "asc"), ("ascending", "asc"), ("oldest", "asc"), ("desc", "desc"), ("descending", "desc"), ("newest", "desc")));
        }

        if (SnowflakeParser.Optional(minId, nameof(minId)) is { } after)
        {
            query.Append("&min_id=").Append(after.ToString(CultureInfo.InvariantCulture));
        }

        if (SnowflakeParser.Optional(maxId, nameof(maxId)) is { } before)
        {
            query.Append("&max_id=").Append(before.ToString(CultureInfo.InvariantCulture));
        }

        if (ToolArguments.OptionalRange(offset, 0, 9975, nameof(offset)) is { } skip && skip > 0)
        {
            query.Append("&offset=").Append(skip.ToString(CultureInfo.InvariantCulture));
        }

        var answer = await DiscordErrors.RunAsync(async () =>
        {
            var parent = await ChannelDescriptions.GetInGuildAsync(rest, guild, forumId, cancellationToken);
            if (parent is not ForumGuildChannel forum)
            {
                throw new McpException($"Channel {forumId} is not a forum or media channel, so it has no posts to search.");
            }

            ChannelTools.RequireKnownTags(forum, tags);
            return await RawRest.GetAsync(rest, $"/channels/{forumId}/threads/search", cancellationToken, query.ToString());
        });

        if (answer?["threads"] is not JsonArray posts)
        {
            // Discord answers 202 while it is still indexing the forum.
            var wait = answer?["retry_after"]?.ToString() ?? "a few";
            return $"Discord is still indexing this forum ({answer?["documents_indexed"] ?? 0} posts so far). Try again in {wait} seconds.";
        }

        if (posts.Count == 0)
        {
            return "No posts matched the search. (Discord adds new posts to its search index after a short delay, so a post made in the last minute may not show yet.)";
        }

        var lines = posts.Select(post =>
            $"- **{post?["name"]}** (ID: {post?["id"]})\n  • Messages: {post?["message_count"]}\n  • Archived: {post?["thread_metadata"]?["archived"]}\n  • Created: {post?["thread_metadata"]?["create_timestamp"]}"
            + $"\n  • Tags: {string.Join(", ", (post?["applied_tags"] as JsonArray ?? []).Select(a => a?.ToString()))}"
            + $"\n  • Jump URL: https://discord.com/channels/{guild.ToString(CultureInfo.InvariantCulture)}/{post?["id"]}");
        return $"Found {posts.Count.ToString(CultureInfo.InvariantCulture)} posts{(answer["has_more"]?.GetValue<bool>() == true ? " (there are more: raise limit or narrow the search)" : string.Empty)}:\n" + string.Join('\n', lines);
    }

    /// <summary>
    /// Add a member to a thread. Leave userId out to make the bot itself join
    /// </summary>
    /// <param name="threadId">Thread ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="userId">User to add. Leave out for the bot</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "add_thread_member", Title = "Add thread member", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.SendMessagesInThreads, When = "Adding another member needs the bot to be able to send messages in the thread")]
    [Description("Add a member to a thread. Leave userId out to make the bot itself join")]
    public async Task<string> AddThreadMember(
        [Description("Thread ID")] string threadId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("User to add. Leave out for the bot")] string? userId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var thread = SnowflakeParser.Require(threadId, nameof(threadId));
        var user = SnowflakeParser.Optional(userId, nameof(userId));

        await DiscordErrors.RunAsync(async () =>
        {
            await RequireThreadAsync(guild, thread, cancellationToken);
            if (user is { } member)
            {
                await rest.AddGuildThreadUserAsync(thread, member, cancellationToken: cancellationToken);
            }
            else
            {
                await rest.JoinGuildThreadAsync(thread, cancellationToken: cancellationToken);
            }
        });

        return string.IsNullOrWhiteSpace(userId) ? $"The bot joined thread {threadId.Trim()}." : $"Added user {userId.Trim()} to thread {threadId.Trim()}.";
    }

    /// <summary>
    /// Remove a member from a thread. Leave userId out to make the bot itself leave
    /// </summary>
    /// <param name="threadId">Thread ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="userId">User to remove. Leave out for the bot</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "remove_thread_member", Title = "Remove thread member", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.ManageThreads, When = "Removing another member needs Manage Threads (or having started the thread)")]
    [Description("Remove a member from a thread. Leave userId out to make the bot itself leave")]
    public async Task<string> RemoveThreadMember(
        [Description("Thread ID")] string threadId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("User to remove. Leave out for the bot")] string? userId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var thread = SnowflakeParser.Require(threadId, nameof(threadId));
        var user = SnowflakeParser.Optional(userId, nameof(userId));

        await DiscordErrors.RunAsync(async () =>
        {
            await RequireThreadAsync(guild, thread, cancellationToken);
            if (user is { } member)
            {
                await rest.DeleteGuildThreadUserAsync(thread, member, cancellationToken: cancellationToken);
            }
            else
            {
                await rest.LeaveGuildThreadAsync(thread, cancellationToken: cancellationToken);
            }
        });

        return string.IsNullOrWhiteSpace(userId) ? $"The bot left thread {threadId.Trim()}." : $"Removed user {userId.Trim()} from thread {threadId.Trim()}.";
    }

    /// <summary>One thread as a multi-line list entry: name, ID, archive and lock state, creation time, message count and link.</summary>
    /// <param name="thread">The thread.</param>
    /// <param name="guild">ID of the server, for the link.</param>
    /// <returns>The text.</returns>
    internal static string Block(GuildThread thread, ulong guild)
        => $"- **{thread.Name}** (ID: {thread.Id.ToString(CultureInfo.InvariantCulture)})\n"
           + $"  • Archived: {thread.Metadata.Archived}\n"
           + $"  • Locked: {thread.Metadata.Locked}\n"
           + $"  • Created: {thread.Metadata.CreateTimestamp:u}\n"
           + $"  • Messages: {thread.MessageCount.ToString(CultureInfo.InvariantCulture)}\n"
           + (thread is PublicGuildThread { AppliedTags: { Count: > 0 } tags } ? $"  • Tags: {string.Join(", ", tags)}\n" : string.Empty)
           + $"  • Jump URL: https://discord.com/channels/{guild.ToString(CultureInfo.InvariantCulture)}/{thread.Id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Refuses a channel that is not a thread of the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="thread">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task RequireThreadAsync(ulong guild, ulong thread, CancellationToken cancellationToken)
    {
        if (await ChannelDescriptions.GetInGuildAsync(rest, guild, thread, cancellationToken) is not GuildThread)
        {
            throw new McpException($"Channel {thread} is not a thread.");
        }
    }

    /// <summary>Checks the auto-archive time is one Discord allows.</summary>
    /// <param name="minutes">60, 1440, 4320 or 10080.</param>
    /// <returns>The matching duration.</returns>
    private static ThreadArchiveDuration ParseArchive(int minutes) => minutes switch
    {
        60 => ThreadArchiveDuration.OneHour,
        1440 => ThreadArchiveDuration.OneDay,
        4320 => ThreadArchiveDuration.ThreeDays,
        10080 => ThreadArchiveDuration.OneWeek,
        _ => throw new McpException("autoArchiveMinutes must be 60, 1440, 4320 or 10080."),
    };
}

/// <summary>The options of a forum post search, as the tool was given them.</summary>
/// <param name="Search">Words in the title, or null.</param>
/// <param name="TagIds">Comma-separated tag IDs, or null.</param>
/// <param name="SortBy">The sort order, or null.</param>
/// <param name="TagSetting">all or any, or null.</param>
/// <param name="SortOrder">asc or desc, or null.</param>
/// <param name="MinId">Only posts after this ID, or null.</param>
/// <param name="MaxId">Only posts before this ID, or null.</param>
/// <param name="Offset">How many posts to skip, or null.</param>
/// <param name="Limit">How many posts to return, 1 to 25.</param>
internal sealed record ThreadSearch(string? Search, string? TagIds, string? SortBy, string? TagSetting, string? SortOrder, string? MinId, string? MaxId, int? Offset, int Limit);
