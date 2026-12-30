using System.ComponentModel;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using ModelContextProtocol.Server;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Channels;

/// <summary>Threads and forum posts: start, list and search them, and add or remove their members.</summary>
[McpServerToolType]
[ToolGroup("Channels")]
public sealed class ThreadTools(RestClient rest, GuildResolver guilds)
{
    /// <summary>
    /// Start a thread. In a forum or media channel this creates a post and needs content (its first message). In a text or announcement
    /// channel give messageId to start the thread from that message, or leave it out for a standalone thread (public by default, or
    /// private in a text channel). The new thread's ID can be used as channelId in send_message and read_messages
    /// </summary>
    /// <param name="channelId">Parent channel ID (text, announcement, forum or media)</param>
    /// <param name="name">Thread or post title (at most 100 characters)</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="content">Forum post: content of the first message</param>
    /// <param name="tagIds">Forum post: comma-separated tag IDs to apply</param>
    /// <param name="messageId">Text or announcement channel: start the thread from this message (it is then always public)</param>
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
    [Description("Start a thread. In a forum or media channel this creates a post and needs content (its first message). In a text or announcement channel give messageId to start the thread from that message, or leave it out for a standalone thread (public by default, or private in a text channel). " +
        "The new thread's ID can be used as channelId in send_message and read_messages")]
    public async Task<string> CreateThread(
        [Description("Parent channel ID (text, announcement, forum or media)")] string channelId,
        [Description("Thread or post title (at most 100 characters)")] string name,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Forum post: content of the first message")] string? content = null,
        [Description("Forum post: comma-separated tag IDs to apply")] string? tagIds = null,
        [Description("Text or announcement channel: start the thread from this message (it is then always public)")] string? messageId = null,
        [Description("Text channel, standalone thread: 'public' (default) or 'private'")] string? visibility = null,
        [Description("Minutes of inactivity before it archives: 60, 1440, 4320 or 10080")] int? autoArchiveMinutes = null,
        [Description("Private thread: whether members can add others")] bool? invitable = null,
        [Description("Seconds a member must wait between messages (0 to 21600; 0 turns slowmode off)")] int? slowmode = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var request = NewThread.Read(name, content, messageId, slowmode, autoArchiveMinutes, tagIds, visibility, invitable);

        var thread = await DiscordErrors.RunAsync(() => request.CreateAsync(rest, guild, channel, reason, cancellationToken));
        return ThreadText.Created(thread, guild);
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
        [Description("Search: how many posts to return (1-25, default 25)")] int limit = ThreadSearch.MaxLimit,
        [Description("Search: whether a post needs all of the tags (default) or any of them")] string? tagSetting = null,
        [Description("Search: asc (oldest first) or desc (newest first, the default)")] string? sortOrder = null,
        [Description("Search: only posts after this ID")] string? minId = null,
        [Description("Search: only posts before this ID")] string? maxId = null,
        [Description("Search: skip this many posts (0-9975)")] int? offset = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = ChannelId.Optional(channelId, nameof(channelId));
        if (search is not null || tagIds is not null || sortBy is not null || tagSetting is not null || sortOrder is not null || minId is not null || maxId is not null || offset is not null)
        {
            return await SearchAsync(guild, channel, status, new ThreadSearch(search, tagIds, sortBy, tagSetting, sortOrder, minId, maxId, offset, limit), cancellationToken);
        }

        var which = ThreadListing.ParseStatus(status, channel);
        var listing = await DiscordErrors.RunAsync(() => ThreadListing.ReadAsync(rest, guild, channel, which, cancellationToken));
        return ThreadText.List(listing, which, guild);
    }

    /// <summary>Searches the posts of a forum or media channel by title words, tags and sort order.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">ID of the forum or media channel, or null (which is refused).</param>
    /// <param name="status">The status argument, which does not combine with a search.</param>
    /// <param name="find">What to search for.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model: the posts found, or when to try again while Discord builds its index.</returns>
    private async Task<string> SearchAsync(GuildId guild, ChannelId? channel, string? status, ThreadSearch find, CancellationToken cancellationToken)
    {
        var (forum, tags, query) = find.ToQuery(channel, status);
        var answer = await DiscordErrors.RunAsync(() => ThreadSearch.SendAsync(rest, guild, forum, tags, query, cancellationToken), nameof(ListThreads));
        return ThreadSearch.Describe(answer, guild);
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
        var thread = ChannelId.Require(threadId, nameof(threadId));
        var user = UserId.Optional(userId, nameof(userId));

        await DiscordErrors.RunAsync(async () =>
        {
            await ChannelOps.RequireThreadAsync(rest, guild, thread, cancellationToken);
            if (user is { } member)
            {
                await rest.AddGuildThreadUserAsync(thread.Value, member.Value, cancellationToken: cancellationToken);
            }
            else
            {
                await rest.JoinGuildThreadAsync(thread.Value, cancellationToken: cancellationToken);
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
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.ManageThreads, When = "Removing another member needs Manage Threads, or having started the thread if it is private")]
    [Description("Remove a member from a thread. Leave userId out to make the bot itself leave")]
    public async Task<string> RemoveThreadMember(
        [Description("Thread ID")] string threadId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("User to remove. Leave out for the bot")] string? userId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var thread = ChannelId.Require(threadId, nameof(threadId));
        var user = UserId.Optional(userId, nameof(userId));

        await DiscordErrors.RunAsync(async () =>
        {
            await ChannelOps.RequireThreadAsync(rest, guild, thread, cancellationToken);
            if (user is { } member)
            {
                await rest.DeleteGuildThreadUserAsync(thread.Value, member.Value, cancellationToken: cancellationToken);
            }
            else
            {
                await rest.LeaveGuildThreadAsync(thread.Value, cancellationToken: cancellationToken);
            }
        });

        return string.IsNullOrWhiteSpace(userId) ? $"The bot left thread {threadId.Trim()}." : $"Removed user {userId.Trim()} from thread {threadId.Trim()}.";
    }
}
