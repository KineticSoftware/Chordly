using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Messages;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Messages;

/// <summary>Messages: send, edit, delete, read and search them, pin and publish them.</summary>
[McpServerToolType]
[ToolGroup("Messages")]
public sealed class MessageTools(RestClient rest, GuildResolver guilds, MessageContentGate contentGate, ChannelServers channelServers)
{
    private const string Target = "Where: give exactly one of channelId (a channel, thread or DM channel) or userId (the direct-message channel with that user)";

    /// <summary>
    /// Send a message to a channel, thread or user (direct message). Can reply to a message and can carry an embed, a poll or stickers,
    /// and can be sent without a notification. Where: give
    /// exactly one of channelId (a channel, thread or DM channel) or userId (the direct-message channel with that user)
    /// </summary>
    /// <param name="channelId">Channel or thread ID</param>
    /// <param name="userId">Discord user ID: send a direct message to this user</param>
    /// <param name="content">Message text (max 2000 characters)</param>
    /// <param name="replyToMessageId">ID of a message in the same channel to reply to</param>
    /// <param name="embed">An embed to attach</param>
    /// <param name="poll">A poll to attach</param>
    /// <param name="stickerIds">Up to 3 sticker IDs, comma-separated (stickers of this server or Discord's standard ones)</param>
    /// <param name="suppressEmbeds">true to send the message without link previews</param>
    /// <param name="silent">true to send the message without notifying anyone</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "send_message", Title = "Send message", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.SendMessages, Optional = Permissions.SendMessagesInThreads | Permissions.EmbedLinks | Permissions.SendPolls, When = "Send Messages in Threads is needed to post inside a thread; Embed Links for an embed; Create Polls for a poll. A direct message needs no permission, but the user must share a server with the bot and allow DMs")]
    [Description("Send a message to a channel, thread or user (direct message). Can reply to a message and can carry an embed, a poll or up to 3 stickers, and can be sent without link previews (suppressEmbeds) or without a notification (silent). " + Target)]
    public async Task<string> SendMessage(
        [Description("Channel or thread ID")] string? channelId = null,
        [Description("Discord user ID: send a direct message to this user")] string? userId = null,
        [Description("Message text (max 2000 characters)")] string? content = null,
        [Description("ID of a message in the same channel to reply to")] string? replyToMessageId = null,
        [Description("An embed to attach")] EmbedInput? embed = null,
        [Description("A poll to attach")] PollInput? poll = null,
        [Description("Up to 3 sticker IDs, comma-separated (stickers of this server or Discord's standard ones)")] string? stickerIds = null,
        [Description("true to send the message without link previews")] bool? suppressEmbeds = null,
        [Description("true to send the message without notifying anyone")] bool? silent = null,
        CancellationToken cancellationToken = default)
    {
        var route = MessageRoute.Parse(channelId, userId);
        var message = OutgoingMessage.Build(replyToMessageId, content, embed, poll, stickerIds, suppressEmbeds, silent);

        var (sent, channel) = await DiscordErrors.RunAsync(async () =>
        {
            var target = await route.ChannelAsync(rest, cancellationToken);
            return (await rest.SendMessageAsync(target.Value, message, cancellationToken: cancellationToken), target);
        });

        return await OutgoingMessage.ConfirmAsync(channelServers, route.User, channel, sent, cancellationToken);
    }

    /// <summary>
    /// Edit a message the bot (or a webhook) sent. Give the parts to change: new text, a new embed (it replaces the embeds now on the
    /// message) or whether link previews are hidden. Where: give exactly one of channelId, userId (DM) or webhookUrl (a message sent by
    /// that webhook)
    /// </summary>
    /// <param name="messageId">Discord message ID</param>
    /// <param name="content">New message text (max 2000 characters). Leave out to keep the text</param>
    /// <param name="channelId">Channel or thread ID</param>
    /// <param name="userId">Discord user ID of the direct-message partner</param>
    /// <param name="webhookUrl">Discord webhook URL, for a message that webhook sent</param>
    /// <param name="embed">An embed that replaces the embeds on the message</param>
    /// <param name="suppressEmbeds">true to hide the link previews and embeds of the message, false to show them again</param>
    /// <param name="threadId">With webhookUrl: the thread the webhook message is in (a webhook's thread message is only found with it)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "edit_message", Title = "Edit message", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.ManageMessages, When = "Discord only lets the bot edit messages it sent itself; on others it can only hide or show link previews, with Manage Messages. A webhook message is edited with the webhook's own token and needs no permission")]
    [Description("Edit a message the bot (or a webhook) sent. Give the parts to change: new text (content), a new embed (it replaces the embeds now on the message) or suppressEmbeds to hide or show link previews. Where: give exactly one of channelId, userId (DM) or webhookUrl (a message sent by that webhook; add threadId when it is in a thread)")]
    public async Task<string> EditMessage(
        [Description("Discord message ID")] string messageId,
        [Description("New message text (max 2000 characters). Leave out to keep the text")] string? content = null,
        [Description("Channel or thread ID")] string? channelId = null,
        [Description("Discord user ID of the direct-message partner")] string? userId = null,
        [Description("Discord webhook URL, for a message that webhook sent")] string? webhookUrl = null,
        [Description("An embed that replaces the embeds on the message")] EmbedInput? embed = null,
        [Description("true to hide the link previews and embeds of the message, false to show them again")] bool? suppressEmbeds = null,
        [Description("With webhookUrl: the thread the webhook message is in (a webhook's thread message is only found with it)")] string? threadId = null,
        CancellationToken cancellationToken = default)
    {
        var route = MessageRoute.Parse(channelId, userId, webhookUrl, allowWebhook: true);
        var edit = MessageEdit.Read(route, messageId, content, embed, suppressEmbeds, threadId);

        var edited = await DiscordErrors.RunAsync(() => edit.SendAsync(rest, route, cancellationToken));
        return $"Message edited successfully (ID: {edited.Id.ToString(CultureInfo.InvariantCulture)}).";
    }

    /// <summary>
    /// Delete one message (messageId) or 2 to 100 recent messages at once (messageIds; Discord refuses the whole call if any of them is
    /// older than 14 days). Where: give exactly one of channelId, userId (DM) or webhookUrl (a message sent by that webhook)
    /// </summary>
    /// <param name="messageId">ID of the one message to delete</param>
    /// <param name="messageIds">IDs of 2 to 100 messages to delete in one call</param>
    /// <param name="channelId">Channel or thread ID</param>
    /// <param name="userId">Discord user ID of the direct-message partner</param>
    /// <param name="webhookUrl">Discord webhook URL, for a message that webhook sent</param>
    /// <param name="reason">Reason for the audit log (bulk delete only)</param>
    /// <param name="threadId">With webhookUrl: the thread the webhook message is in (a webhook's thread message is only found with it)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_message", Title = "Delete messages", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.ManageMessages, When = "Manage Messages is needed to delete messages written by other people and for bulk delete. A webhook message is deleted with the webhook's own token and needs no permission")]
    [Description("Delete one message (messageId) or 2 to 100 recent messages at once (messageIds; Discord refuses the whole call if any of them is older than 14 days). Where: give exactly one of channelId, userId (DM) or webhookUrl (a message sent by that webhook; add threadId when it is in a thread)")]
    public async Task<string> DeleteMessage(
        [Description("ID of the one message to delete")] string? messageId = null,
        [Description("IDs of 2 to 100 messages to delete in one call")] IReadOnlyList<string>? messageIds = null,
        [Description("Channel or thread ID")] string? channelId = null,
        [Description("Discord user ID of the direct-message partner")] string? userId = null,
        [Description("Discord webhook URL, for a message that webhook sent")] string? webhookUrl = null,
        [Description("Reason for the audit log (bulk delete only)")] string? reason = null,
        [Description("With webhookUrl: the thread the webhook message is in (a webhook's thread message is only found with it)")] string? threadId = null,
        CancellationToken cancellationToken = default)
    {
        var route = MessageRoute.Parse(channelId, userId, webhookUrl, allowWebhook: true);
        var thread = route.WebhookThread(threadId);
        var one = MessageId.Optional(messageId, nameof(messageId));
        if ((one is null) == (messageIds is null or { Count: 0 }))
        {
            throw new McpException("Give either messageId (one message) or messageIds (2 to 100 messages).");
        }

        if (one is { } single)
        {
            await DiscordErrors.RunAsync(() => MessageDeletion.DeleteAsync(rest, route, single, thread, cancellationToken));
            return "Message deleted successfully.";
        }

        var ids = MessageDeletion.BulkIds(route, messageIds);

        await DiscordErrors.RunAsync(async () => await rest.DeleteMessagesAsync((await route.ChannelAsync(rest, cancellationToken)).Value, ids, ToolArguments.Reason(reason), cancellationToken));
        return $"Deleted {ids.Count.ToString(CultureInfo.InvariantCulture)} messages.";
    }

    /// <summary>
    /// Read messages, newest first. Default: the latest `count` messages; page with before, after or around (at most one). Other modes:
    /// messageId (one message, with attachments and the message it replies to), repliesToMessageId (scans the messages after it for
    /// replies), pinned (the pinned messages). Where: give exactly one of channelId (a channel, thread or DM channel) or userId (the
    /// direct-message channel with that user), or webhookUrl with messageId for a webhook message
    /// </summary>
    /// <param name="channelId">Channel or thread ID</param>
    /// <param name="userId">Discord user ID of the direct-message partner</param>
    /// <param name="count">Number of messages to retrieve (1-100, default 100)</param>
    /// <param name="before">Message ID: fetch messages before this message</param>
    /// <param name="after">Message ID: fetch messages after this message</param>
    /// <param name="around">Message ID: fetch messages around this message</param>
    /// <param name="messageId">Message ID: return just this message, with its attachments</param>
    /// <param name="repliesToMessageId">Message ID: find replies to this message in the messages posted after it</param>
    /// <param name="pinned">Return the pinned messages instead of recent ones</param>
    /// <param name="webhookUrl">Discord webhook URL, only together with messageId</param>
    /// <param name="threadId">With webhookUrl: the thread the webhook message is in (a webhook's thread message is only found with it)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "read_messages", Title = "Read messages", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory, When = "A direct message needs no permission")]
    [Description("Read messages, newest first. Default: the latest `count` messages; page with before, after or around (at most one). Other modes: messageId (one message, with attachments and the message it replies to), repliesToMessageId (scans the messages after it for replies), pinned (the pinned messages). Messages show attachments, polls with their votes, forwarded content, reaction counts and embeds; long embed text is cut except with messageId. " + Target + ", or webhookUrl with messageId for a webhook message")]
    public async Task<string> ReadMessages(
        [Description("Channel or thread ID")] string? channelId = null,
        [Description("Discord user ID of the direct-message partner")] string? userId = null,
        [Description("Number of messages to retrieve (1-100, default 100)")] int count = 100,
        [Description("Message ID: fetch messages before this message")] string? before = null,
        [Description("Message ID: fetch messages after this message")] string? after = null,
        [Description("Message ID: fetch messages around this message")] string? around = null,
        [Description("Message ID: return just this message, with its attachments")] string? messageId = null,
        [Description("Message ID: find replies to this message in the messages posted after it")] string? repliesToMessageId = null,
        [Description("Return the pinned messages instead of recent ones")] bool pinned = false,
        [Description("Discord webhook URL, only together with messageId")] string? webhookUrl = null,
        [Description("With webhookUrl: the thread the webhook message is in (a webhook's thread message is only found with it)")] string? threadId = null,
        CancellationToken cancellationToken = default)
    {
        var route = MessageRoute.Parse(channelId, userId, webhookUrl, allowWebhook: true);
        var thread = route.WebhookThread(threadId);
        var single = MessageId.Optional(messageId, nameof(messageId));
        var repliesTo = MessageId.Optional(repliesToMessageId, nameof(repliesToMessageId));
        ToolArguments.Range(count, 1, 100, nameof(count));

        var modes = (single is null ? 0 : 1) + (repliesTo is null ? 0 : 1) + (pinned ? 1 : 0);
        if (modes > 1)
        {
            throw new McpException("messageId, repliesToMessageId and pinned are separate modes; use one.");
        }

        if (route.Webhook is not null && single is null)
        {
            throw new McpException("With webhookUrl, give the messageId to read.");
        }

        if (single is { } one)
        {
            var (fetched, holder) = await DiscordErrors.RunAsync(() => MessageDetails.FetchAsync(rest, route, one, thread, cancellationToken));
            return await contentGate.WithNoticeAsync(await MessageDetails.DescribeAsync(rest, fetched, holder, cancellationToken), cancellationToken);
        }

        if (repliesTo is { } target)
        {
            var channel = await DiscordErrors.RunAsync(() => route.ChannelAsync(rest, cancellationToken));
            var scanned = await MessageReader.ScanAfterAsync(rest, channel, target, MessageListText.ReplyScanDepth, nameof(ReadMessages), cancellationToken);
            return await contentGate.WithNoticeAsync(MessageListText.Replies(scanned, target), cancellationToken);
        }

        if (pinned)
        {
            var pins = await DiscordErrors.RunAsync(async () => await PinReader.ReadAsync(rest, await route.ChannelAsync(rest, cancellationToken), count, cancellationToken));
            return pins.Count == 0 ? "No pinned messages." : await contentGate.WithNoticeAsync(MessageListText.Pins(pins), cancellationToken);
        }

        var history = await DiscordErrors.RunAsync(async () => await route.ChannelAsync(rest, cancellationToken));
        return await contentGate.WithNoticeAsync(
            await MessageReader.ReadAsync(rest, history, count, before, after, around, nameof(ReadMessages), cancellationToken),
            cancellationToken);
    }

    /// <summary>
    /// Search messages for text (case-insensitive). With channelId it scans that channel's or thread's most recent messages (up to
    /// limit, newest first). Without channelId it uses Discord's server-wide search, which also takes filters (author, mentions,
    /// replies, links, files, dates and more); a fresh search index may answer 'still indexing', retry shortly
    /// </summary>
    /// <param name="searchText">Text to search for. Needed with channelId; optional in the server-wide search when a filter is given</param>
    /// <param name="channelId">Channel or thread ID: scan just this channel (the filters below do not apply)</param>
    /// <param name="guildId">Discord server ID for the server-wide search (optional if a default server is configured)</param>
    /// <param name="authorId">Only messages by these user IDs, comma-separated (server-wide search only)</param>
    /// <param name="limit">Channel scan: how many recent messages to check (1-1000, default 500). Server-wide: how many results (1-100, default 25)</param>
    /// <param name="sortBy">Server-wide: relevance or timestamp</param>
    /// <param name="sortOrder">Server-wide: asc (oldest first) or desc (newest first, the default)</param>
    /// <param name="slop">Server-wide: how many words may sit between the words searched for (0-100)</param>
    /// <param name="authorType">Server-wide: comma-separated user, bot, webhook; put not_ in front to exclude, e.g. not_bot</param>
    /// <param name="mentions">Server-wide: messages that mention these user IDs, comma-separated</param>
    /// <param name="mentionsRoleId">Server-wide: messages that mention these role IDs, comma-separated</param>
    /// <param name="repliedToUserId">Server-wide: replies to these user IDs, comma-separated</param>
    /// <param name="repliedToMessageId">Server-wide: replies to these message IDs, comma-separated</param>
    /// <param name="mentionEveryone">Server-wide: true for only messages that mention @everyone or @here; Discord ignores false</param>
    /// <param name="minId">Server-wide: only messages after this message ID</param>
    /// <param name="maxId">Server-wide: only messages before this message ID</param>
    /// <param name="offset">Server-wide: skip this many results (0-9975)</param>
    /// <param name="has">Server-wide: comma-separated link, embed, file, image, video, sound, sticker, poll, snapshot; not_ in front excludes</param>
    /// <param name="linkHostname">Server-wide: messages linking to these host names, comma-separated</param>
    /// <param name="embedProvider">Server-wide: messages with an embed from these providers, comma-separated</param>
    /// <param name="embedType">Server-wide: comma-separated image, video, gif, sound, article</param>
    /// <param name="attachmentExtension">Server-wide: messages with a file of these types, comma-separated, e.g. png,pdf</param>
    /// <param name="attachmentFilename">Server-wide: messages with a file of these names, comma-separated</param>
    /// <param name="pinned">Server-wide: true for pinned messages only; Discord ignores false</param>
    /// <param name="includeNsfw">Server-wide: true to include results from age-restricted channels</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "search_messages", Title = "Search messages", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory)]
    [Description("Search messages for text (case-insensitive). With channelId it scans that channel's or thread's most recent messages (up to limit, newest first); " +
        "the scan matches polls too, but not embed text. " +
        "Without channelId it uses Discord's server-wide search (refused without the Message Content intent), which also takes filters: author, mentions, replies, " +
        "links, files, embeds, dates (minId and maxId), pinned and sorting. A fresh search index may answer 'still indexing', retry shortly")]
    public async Task<string> SearchMessages(
        [Description("Text to search for. Needed with channelId; optional in the server-wide search when a filter is given")] string? searchText = null,
        [Description("Channel or thread ID: scan just this channel (the filters below do not apply)")] string? channelId = null,
        [Description("Discord server ID for the server-wide search (optional if a default server is configured)")] string? guildId = null,
        [Description("Only messages by these user IDs, comma-separated (server-wide search only)")] string? authorId = null,
        [Description("Channel scan: how many recent messages to check (1-1000, default 500). Server-wide: how many results (1-100, default 25)")] int? limit = null,
        [Description("Server-wide: relevance or timestamp")] string? sortBy = null,
        [Description("Server-wide: asc (oldest first) or desc (newest first, the default)")] string? sortOrder = null,
        [Description("Server-wide: how many words may sit between the words searched for (0-100)")] int? slop = null,
        [Description("Server-wide: comma-separated user, bot, webhook; put not_ in front to exclude, e.g. not_bot")] string? authorType = null,
        [Description("Server-wide: messages that mention these user IDs, comma-separated")] string? mentions = null,
        [Description("Server-wide: messages that mention these role IDs, comma-separated")] string? mentionsRoleId = null,
        [Description("Server-wide: replies to these user IDs, comma-separated")] string? repliedToUserId = null,
        [Description("Server-wide: replies to these message IDs, comma-separated")] string? repliedToMessageId = null,
        [Description("Server-wide: true for only messages that mention @everyone or @here; Discord ignores false")] bool? mentionEveryone = null,
        [Description("Server-wide: only messages after this message ID")] string? minId = null,
        [Description("Server-wide: only messages before this message ID")] string? maxId = null,
        [Description("Server-wide: skip this many results (0-9975)")] int? offset = null,
        [Description("Server-wide: comma-separated link, embed, file, image, video, sound, sticker, poll, snapshot; not_ in front excludes")] string? has = null,
        [Description("Server-wide: messages linking to these host names, comma-separated")] string? linkHostname = null,
        [Description("Server-wide: messages with an embed from these providers, comma-separated")] string? embedProvider = null,
        [Description("Server-wide: comma-separated image, video, gif, sound, article")] string? embedType = null,
        [Description("Server-wide: messages with a file of these types, comma-separated, e.g. png,pdf")] string? attachmentExtension = null,
        [Description("Server-wide: messages with a file of these names, comma-separated")] string? attachmentFilename = null,
        [Description("Server-wide: true for pinned messages only; Discord ignores false")] bool? pinned = null,
        [Description("Server-wide: true to include results from age-restricted channels")] bool? includeNsfw = null,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Optional(channelId, nameof(channelId));
        var filters = MessageSearch.Parse(new MessageSearchArguments
        {
            SearchText = searchText,
            AuthorId = authorId,
            Slop = slop,
            AuthorType = authorType,
            Mentions = mentions,
            MentionsRoleId = mentionsRoleId,
            RepliedToUserId = repliedToUserId,
            RepliedToMessageId = repliedToMessageId,
            MentionEveryone = mentionEveryone,
            MinId = minId,
            MaxId = maxId,
            Has = has,
            LinkHostname = linkHostname,
            EmbedProvider = embedProvider,
            EmbedType = embedType,
            AttachmentExtension = attachmentExtension,
            AttachmentFilename = attachmentFilename,
            Pinned = pinned,
            IncludeNsfw = includeNsfw,
            SortBy = sortBy,
            SortOrder = sortOrder,
            Offset = offset,
        });

        if (channel is { } scanChannel)
        {
            var needle = filters.RequireScannable(searchText);
            var max = ToolArguments.Range(limit ?? 500, 1, 1000, nameof(limit));
            var matches = await DiscordErrors.RunAsync(() => ChannelSearch.RunAsync(rest, scanChannel, needle, max, cancellationToken));
            return await contentGate.WithNoticeAsync(matches, cancellationToken);
        }

        filters.RequireSearchable();
        var guild = guilds.Resolve(guildId);
        var wanted = ToolArguments.Range(limit ?? 25, 1, 100, nameof(limit));
        using var page = await DiscordErrors.RunAsync(() => filters.RunAsync(rest, guild, wanted, cancellationToken), refusedNote: DiscordErrors.SearchIntentNote);

        return page is { Messages.Count: 0, Indexing: true }
            ? MessageListText.StillIndexing
            : await contentGate.WithNoticeAsync(MessageListText.Found(page, searchText, filters.Offset), cancellationToken);
    }

    /// <summary>
    /// Pin a message to its channel (pinned = true, default) or unpin it (pinned = false). A channel holds at most 250 pins
    /// </summary>
    /// <param name="channelId">Discord channel ID</param>
    /// <param name="messageId">Discord message ID</param>
    /// <param name="pinned">true to pin, false to unpin</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "pin_message", Title = "Pin or unpin message", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory | Permissions.PinMessages)]
    [Description("Pin a message to its channel (pinned = true, default) or unpin it (pinned = false). A channel holds at most 250 pins")]
    public async Task<string> PinMessage(
        [Description("Discord channel ID")] string channelId,
        [Description("Discord message ID")] string messageId,
        [Description("true to pin, false to unpin")] bool pinned = true,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var message = MessageId.Require(messageId, nameof(messageId));

        await DiscordErrors.RunAsync(() => pinned
            ? rest.PinMessageAsync(channel.Value, message.Value, ToolArguments.Reason(reason), cancellationToken)
            : rest.UnpinMessageAsync(channel.Value, message.Value, ToolArguments.Reason(reason), cancellationToken));
        return pinned ? "Message pinned." : "Message unpinned.";
    }

    /// <summary>
    /// Publish (crosspost) a message from an announcement channel to every server that follows it
    /// </summary>
    /// <param name="channelId">Discord announcement channel ID</param>
    /// <param name="messageId">Discord message ID</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "publish_message", Title = "Publish announcement", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory | Permissions.SendMessages, Optional = Permissions.ManageMessages, When = "Manage Messages is needed to publish other people's messages")]
    [Description("Publish (crosspost) a message from an announcement channel to every server that follows it")]
    public async Task<string> PublishMessage(
        [Description("Discord announcement channel ID")] string channelId,
        [Description("Discord message ID")] string messageId,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var message = MessageId.Require(messageId, nameof(messageId));

        await DiscordErrors.RunAsync(() => rest.CrosspostMessageAsync(channel.Value, message.Value, cancellationToken: cancellationToken));
        return "Message published to the servers that follow this channel.";
    }
}
