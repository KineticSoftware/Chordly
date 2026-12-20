using System.ComponentModel;
using System.Globalization;
using System.Text;
using Chordly.Access;
using Chordly.Common;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Messages;

/// <summary>Messages: send, edit, delete, read and search them, pin and publish them.</summary>
[McpServerToolType]
[ToolGroup("Messages")]
public sealed class MessageTools(RestClient rest, GuildResolver guilds, MessageContentGate contentGate)
{
    private const int MaxMessageLength = 2000;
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
        var reply = SnowflakeParser.Optional(replyToMessageId, nameof(replyToMessageId));
        var stickers = ToolArguments.Ids(stickerIds, nameof(stickerIds));
        if (stickers.Length > 3)
        {
            throw new McpException("A message can carry at most 3 stickers.");
        }

        if (string.IsNullOrWhiteSpace(content) && embed is null && poll is null && stickers.Length == 0)
        {
            throw new McpException("Give content, an embed, a poll or a sticker.");
        }

        if (!string.IsNullOrWhiteSpace(content))
        {
            ToolArguments.RequireMessageLength(content, nameof(content), MaxMessageLength);
        }

        var properties = new MessageProperties
        {
            Content = string.IsNullOrWhiteSpace(content) ? null : content,
            AllowedMentions = Mentions.UsersOnly(),
            Embeds = embed is null ? null : [embed.ToProperties()],
            Poll = poll?.ToProperties(),
            StickerIds = stickers.Length == 0 ? null : stickers,
            Flags = SendFlags(suppressEmbeds, silent),
        };

        var (sent, channel) = await DiscordErrors.RunAsync(async () =>
        {
            var target = await route.ChannelAsync(rest, cancellationToken);
            if (reply is { } replyTo)
            {
                properties.MessageReference = MessageReferenceProperties.Reply(replyTo);
            }

            return (await rest.SendMessageAsync(target, properties, cancellationToken: cancellationToken), target);
        });

        if (route.User is { } user)
        {
            return $"Message sent successfully to user {user.ToString(CultureInfo.InvariantCulture)}. Message link: {MessageFormatter.JumpUrl(null, sent)}";
        }

        // REST messages carry no guild ID, so a correct jump link needs one more call. The message is already posted, so a
        // failure here must not turn the result into an error (the caller would retry and send it twice).
        try
        {
            var found = await rest.GetChannelAsync(channel, cancellationToken: cancellationToken);
            return $"Message sent successfully. Message link: {MessageFormatter.JumpUrl((found as IGuildChannel)?.GuildId, sent)}";
        }
        catch (RestException)
        {
            return $"Message sent successfully (ID: {sent.Id.ToString(CultureInfo.InvariantCulture)} in channel {channel.ToString(CultureInfo.InvariantCulture)}; the jump link could not be built).";
        }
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
    [RequiresDiscordPermissions(Permissions.ViewChannel, When = "Discord only lets the bot edit messages it sent itself. A webhook message is edited with the webhook's own token and needs no permission")]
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
        var message = SnowflakeParser.Require(messageId, nameof(messageId));
        var thread = WebhookThread(route, threadId);
        if (content is null && embed is null && suppressEmbeds is null)
        {
            throw new McpException("Nothing to change: give content, embed or suppressEmbeds.");
        }

        if (content is not null)
        {
            ToolArguments.RequireMessageLength(content, nameof(content), MaxMessageLength);
        }

        var embeds = embed is null ? null : new[] { embed.ToProperties() };

        var edited = await DiscordErrors.RunAsync(async () =>
        {
            if (route.Webhook is { } hook)
            {
                // Discord replaces all of a message's flags on an edit, so the ones it has now are read first and carried over.
                var flags = suppressEmbeds is { } hide
                    ? WithSuppressEmbeds((await rest.GetWebhookMessageAsync(hook.Id, hook.Token, message, thread, cancellationToken: cancellationToken)).Flags, hide)
                    : (MessageFlags?)null;
                return await rest.ModifyWebhookMessageAsync(hook.Id, hook.Token, message, o =>
                {
                    o.Content = content;
                    o.Embeds = embeds;
                    o.Flags = flags;
                    o.AllowedMentions = Mentions.UsersOnly();
                }, thread, cancellationToken: cancellationToken);
            }

            var channel = await route.ChannelAsync(rest, cancellationToken);
            var current = suppressEmbeds is { } hideEmbeds
                ? WithSuppressEmbeds((await rest.GetMessageAsync(channel, message, cancellationToken: cancellationToken)).Flags, hideEmbeds)
                : (MessageFlags?)null;
            return await rest.ModifyMessageAsync(channel, message, o =>
            {
                o.Content = content;
                o.Embeds = embeds;
                o.Flags = current;
                o.AllowedMentions = Mentions.UsersOnly();
            }, cancellationToken: cancellationToken);
        });

        return $"Message edited successfully (ID: {edited.Id.ToString(CultureInfo.InvariantCulture)}).";
    }

    /// <summary>The thread a webhook message is in. Only a webhook message needs one; a channel or thread ID already says where the message is.</summary>
    /// <param name="route">Where the message is.</param>
    /// <param name="threadId">The thread ID the tool was given, or null.</param>
    /// <returns>The thread, or null when none was given.</returns>
    private static ulong? WebhookThread(MessageRoute route, string? threadId)
    {
        var thread = SnowflakeParser.Optional(threadId, nameof(threadId));
        return thread is not null && route.Webhook is null
            ? throw new McpException("threadId only goes with webhookUrl. For a channel or a direct message, give the thread's own ID as channelId.")
            : thread;
    }

    /// <summary>The flags of a message being sent: no link previews and no notification.</summary>
    /// <param name="suppressEmbeds">true to hide link previews.</param>
    /// <param name="silent">true to send without notifying anyone.</param>
    /// <returns>The flags, or null when neither was asked for.</returns>
    internal static MessageFlags? SendFlags(bool? suppressEmbeds, bool? silent)
    {
        var flags = (suppressEmbeds == true ? MessageFlags.SuppressEmbeds : 0) | (silent == true ? MessageFlags.SuppressNotifications : 0);
        return flags == 0 ? null : flags;
    }

    /// <summary>Turns the link-preview flag of a message on or off and leaves its other flags alone.</summary>
    /// <param name="current">The message's flags now.</param>
    /// <param name="suppress">true to hide the embeds, false to show them.</param>
    /// <returns>The flags to send.</returns>
    private static MessageFlags WithSuppressEmbeds(MessageFlags current, bool suppress)
        => suppress ? current | MessageFlags.SuppressEmbeds : current & ~MessageFlags.SuppressEmbeds;

    /// <summary>
    /// Delete one message (messageId) or 2 to 100 recent messages at once (messageIds; Discord ignores messages older than 14 days in
    /// bulk). Where: give exactly one of channelId, userId (DM) or webhookUrl (a message sent by that webhook)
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
    [Description("Delete one message (messageId) or 2 to 100 recent messages at once (messageIds; Discord ignores messages older than 14 days in bulk). Where: give exactly one of channelId, userId (DM) or webhookUrl (a message sent by that webhook; add threadId when it is in a thread)")]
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
        var thread = WebhookThread(route, threadId);
        var one = SnowflakeParser.Optional(messageId, nameof(messageId));
        if ((one is null) == (messageIds is null or { Count: 0 }))
        {
            throw new McpException("Give either messageId (one message) or messageIds (2 to 100 messages).");
        }

        if (one is { } single)
        {
            await DiscordErrors.RunAsync(async () =>
            {
                if (route.Webhook is { } hook)
                {
                    await rest.DeleteWebhookMessageAsync(hook.Id, hook.Token, single, thread, cancellationToken: cancellationToken);
                    return;
                }

                await rest.DeleteMessageAsync(await route.ChannelAsync(rest, cancellationToken), single, cancellationToken: cancellationToken);
            });
            return "Message deleted successfully.";
        }

        if (route.Webhook is not null)
        {
            throw new McpException("A webhook's messages are deleted one at a time: use messageId.");
        }

        if (messageIds is not { Count: >= 2 and <= 100 })
        {
            throw new McpException("messageIds needs 2 to 100 IDs; use messageId for a single message.");
        }

        var ids = new List<ulong>(messageIds.Count);
        var position = 0;
        foreach (var raw in messageIds)
        {
            if (!SnowflakeParser.TryParse(raw, out var id))
            {
                throw SnowflakeParser.Failure(raw, $"messageIds[{position}]");
            }

            if (!ids.Contains(id))
            {
                ids.Add(id);
            }

            position++;
        }

        await DiscordErrors.RunAsync(async () => await rest.DeleteMessagesAsync(await route.ChannelAsync(rest, cancellationToken), ids, ToolArguments.Reason(reason), cancellationToken));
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
    [Description("Read messages, newest first. Default: the latest `count` messages; page with before, after or around (at most one). Other modes: messageId (one message, with attachments and the message it replies to), repliesToMessageId (scans the messages after it for replies), pinned (the pinned messages). " + Target + ", or webhookUrl with messageId for a webhook message")]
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
        var thread = WebhookThread(route, threadId);
        var single = SnowflakeParser.Optional(messageId, nameof(messageId));
        var repliesTo = SnowflakeParser.Optional(repliesToMessageId, nameof(repliesToMessageId));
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
            return await contentGate.WithNoticeAsync(await ReadOneAsync(route, one, thread, cancellationToken), cancellationToken);
        }

        if (repliesTo is { } target)
        {
            var channel = await DiscordErrors.RunAsync(() => route.ChannelAsync(rest, cancellationToken));
            var scanned = await MessageReader.ScanAfterAsync(rest, channel, target, 500, nameof(ReadMessages), cancellationToken);
            List<RestMessage> replies = [];
            foreach (var candidate in scanned)
            {
                if (candidate.MessageReference?.MessageId == target)
                {
                    replies.Add(candidate);
                }
            }

            replies.Sort(static (a, b) => a.Id.CompareTo(b.Id));
            if (replies.Count == 0)
            {
                return await contentGate.WithNoticeAsync(
                    $"No replies to message {target.ToString(CultureInfo.InvariantCulture)} found in the {scanned.Count.ToString(CultureInfo.InvariantCulture)} messages scanned after it. Discord has no replies lookup, so only the 500 messages after it are checked.",
                    cancellationToken);
            }

            StringBuilder sb = new();
            sb.Append(CultureInfo.InvariantCulture, $"**Found {replies.Count} replies (scanned {scanned.Count} messages):** \n");
            MessageFormatter.AppendAll(sb, replies);
            return await contentGate.WithNoticeAsync(sb.ToString(), cancellationToken);
        }

        if (pinned)
        {
            var pins = await DiscordErrors.RunAsync(async () => await rest.GetChannelPinsAsync(await route.ChannelAsync(rest, cancellationToken)).Take(count).ToListAsync(cancellationToken));
            if (pins.Count == 0)
            {
                return "No pinned messages.";
            }

            StringBuilder sb = new();
            sb.Append(CultureInfo.InvariantCulture, $"**{pins.Count} pinned messages:** \n");
            MessageFormatter.AppendAll(sb, pins.Select(p => p.Message).ToArray());
            return await contentGate.WithNoticeAsync(sb.ToString(), cancellationToken);
        }

        var history = await DiscordErrors.RunAsync(async () => await route.ChannelAsync(rest, cancellationToken));
        return await contentGate.WithNoticeAsync(
            await MessageReader.ReadAsync(rest, history, count, before, after, around, nameof(ReadMessages), cancellationToken),
            cancellationToken);
    }

    /// <summary>Reads one message by its ID, through a webhook when the destination is one.</summary>
    /// <param name="route">Where the message is.</param>
    /// <param name="message">ID of the message.</param>
    /// <param name="thread">The thread a webhook message is in, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    private async Task<string> ReadOneAsync(MessageRoute route, ulong message, ulong? thread, CancellationToken cancellationToken)
    {
        var (fetched, channel) = await DiscordErrors.RunAsync(async () =>
        {
            if (route.Webhook is { } hook)
            {
                return (await rest.GetWebhookMessageAsync(hook.Id, hook.Token, message, thread, cancellationToken: cancellationToken), 0UL);
            }

            var id = await route.ChannelAsync(rest, cancellationToken);
            return (await rest.GetMessageAsync(id, message, cancellationToken: cancellationToken), id);
        }, nameof(ReadMessages));

        var text = MessageFormatter.Format(fetched);
        if (fetched.Attachments.Count > 0)
        {
            StringBuilder sb = new(text);
            sb.Append("\n**Attachments:**");
            foreach (var attachment in fetched.Attachments)
            {
                sb.Append("\n- (Attachment ID: ").Append(attachment.Id).Append(") `").Append(attachment.FileName).Append("` (");
                MessageFormatter.AppendSize(sb, attachment.Size);
                sb.Append(", ").Append(attachment.ContentType ?? "unknown").Append(")\n  URL: ").Append(attachment.Url).Append("\n  Proxy URL: ").Append(attachment.ProxyUrl);
            }

            text = sb.ToString();
        }

        if (fetched.Type != MessageType.Reply || fetched.MessageReference?.MessageId is not { } referencedId)
        {
            return text;
        }

        var referenced = fetched.ReferencedMessage;
        if (referenced is null && channel != 0)
        {
            try
            {
                referenced = await rest.GetMessageAsync(channel, referencedId, cancellationToken: cancellationToken);
            }
            catch (RestException)
            {
                // The original may have been deleted; the reply is still worth returning.
            }
        }

        return referenced is null
            ? $"{text}\n**Replying to:** message {referencedId.ToString(CultureInfo.InvariantCulture)} (deleted or not available)"
            : $"{text}\n**Replying to:**\n{MessageFormatter.Format(referenced)}";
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
    /// <param name="mentionEveryone">Server-wide: true for messages that mention @everyone or @here, false for those that do not</param>
    /// <param name="minId">Server-wide: only messages after this message ID</param>
    /// <param name="maxId">Server-wide: only messages before this message ID</param>
    /// <param name="offset">Server-wide: skip this many results (0-9975)</param>
    /// <param name="has">Server-wide: comma-separated link, embed, file, image, video, sound, sticker, poll, snapshot; not_ in front excludes</param>
    /// <param name="linkHostname">Server-wide: messages linking to these host names, comma-separated</param>
    /// <param name="embedProvider">Server-wide: messages with an embed from these providers, comma-separated</param>
    /// <param name="embedType">Server-wide: comma-separated image, video, gif, sound, article</param>
    /// <param name="attachmentExtension">Server-wide: messages with a file of these types, comma-separated, e.g. png,pdf</param>
    /// <param name="attachmentFilename">Server-wide: messages with a file of these names, comma-separated</param>
    /// <param name="pinned">Server-wide: true for pinned messages only, false for unpinned only</param>
    /// <param name="includeNsfw">Server-wide: true to include results from age-restricted channels</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "search_messages", Title = "Search messages", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory)]
    [Description("Search messages for text (case-insensitive). With channelId it scans that channel's or thread's most recent messages (up to limit, newest first). " +
        "Without channelId it uses Discord's server-wide search (needs the Message Content intent to match other people's text), which also takes filters: author, mentions, replies, " +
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
        [Description("Server-wide: true for messages that mention @everyone or @here, false for those that do not")] bool? mentionEveryone = null,
        [Description("Server-wide: only messages after this message ID")] string? minId = null,
        [Description("Server-wide: only messages before this message ID")] string? maxId = null,
        [Description("Server-wide: skip this many results (0-9975)")] int? offset = null,
        [Description("Server-wide: comma-separated link, embed, file, image, video, sound, sticker, poll, snapshot; not_ in front excludes")] string? has = null,
        [Description("Server-wide: messages linking to these host names, comma-separated")] string? linkHostname = null,
        [Description("Server-wide: messages with an embed from these providers, comma-separated")] string? embedProvider = null,
        [Description("Server-wide: comma-separated image, video, gif, sound, article")] string? embedType = null,
        [Description("Server-wide: messages with a file of these types, comma-separated, e.g. png,pdf")] string? attachmentExtension = null,
        [Description("Server-wide: messages with a file of these names, comma-separated")] string? attachmentFilename = null,
        [Description("Server-wide: true for pinned messages only, false for unpinned only")] bool? pinned = null,
        [Description("Server-wide: true to include results from age-restricted channels")] bool? includeNsfw = null,
        CancellationToken cancellationToken = default)
    {
        var channel = SnowflakeParser.Optional(channelId, nameof(channelId));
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
            ToolArguments.RequireText(searchText, nameof(searchText));
            if (filters.HasOtherFilters)
            {
                throw new McpException("The filters (sortBy, slop, authorType, mentions, has, minId and the others) only work in the server-wide search; leave channelId out to use them.");
            }

            var max = ToolArguments.Range(limit ?? 500, 1, 1000, nameof(limit));
            var scanned = await MessageReader.ScanRecentAsync(rest, scanChannel, max, nameof(SearchMessages), cancellationToken);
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
                return await contentGate.WithNoticeAsync(
                    $"No messages containing '{searchText}' in the {scanned.Count.ToString(CultureInfo.InvariantCulture)} most recent messages.",
                    cancellationToken);
            }

            StringBuilder sb = new();
            sb.Append(CultureInfo.InvariantCulture, $"**Found {matches.Count} matching messages (scanned {scanned.Count}):** \n");
            MessageFormatter.AppendAll(sb, matches);
            return await contentGate.WithNoticeAsync(sb.ToString(), cancellationToken);
        }

        if (filters.IsEmpty)
        {
            throw new McpException("Give searchText or at least one filter (authorId, authorType, mentions, has, minId and so on).");
        }

        if (filters.Content is { Length: > 1024 })
        {
            throw new McpException("searchText is too long for the server-wide search; Discord allows at most 1024 characters.");
        }

        var guild = guilds.Resolve(guildId);
        var wanted = ToolArguments.Range(limit ?? 25, 1, 100, nameof(limit));
        var page = await DiscordErrors.RunAsync(() => filters.RunAsync(rest, guild, wanted, cancellationToken));

        if (page.Messages.Count == 0)
        {
            return page.Indexing
                ? "Discord is still building the search index for this server; try again in a few seconds."
                : await contentGate.WithNoticeAsync(
                    string.IsNullOrWhiteSpace(searchText) ? "No messages found for those filters." : $"No messages found for '{searchText}'.",
                    cancellationToken);
        }

        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"**Found {page.Messages.Count} messages");
        if (page.Total is { } total && total > page.Messages.Count + filters.Offset)
        {
            text.Append(CultureInfo.InvariantCulture, $" (Discord counts {total} in all)");
        }

        text.Append(":** \n");
        for (var i = 0; i < page.Messages.Count; i++)
        {
            if (i > 0)
            {
                text.Append('\n');
            }

            MessageFormatter.AppendJson(text, page.Messages[i]);
        }

        return await contentGate.WithNoticeAsync(text.ToString(), cancellationToken);
    }

    /// <summary>
    /// Pin a message to its channel (pinned = true, default) or unpin it (pinned = false). A channel holds at most 50 pins
    /// </summary>
    /// <param name="channelId">Discord channel ID</param>
    /// <param name="messageId">Discord message ID</param>
    /// <param name="pinned">true to pin, false to unpin</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "pin_message", Title = "Pin or unpin message", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.PinMessages)]
    [Description("Pin a message to its channel (pinned = true, default) or unpin it (pinned = false). A channel holds at most 50 pins")]
    public async Task<string> PinMessage(
        [Description("Discord channel ID")] string channelId,
        [Description("Discord message ID")] string messageId,
        [Description("true to pin, false to unpin")] bool pinned = true,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        var message = SnowflakeParser.Require(messageId, nameof(messageId));

        await DiscordErrors.RunAsync(() => pinned
            ? rest.PinMessageAsync(channel, message, ToolArguments.Reason(reason), cancellationToken)
            : rest.UnpinMessageAsync(channel, message, ToolArguments.Reason(reason), cancellationToken));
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
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.SendMessages, Optional = Permissions.ManageMessages, When = "Manage Messages is needed to publish other people's messages")]
    [Description("Publish (crosspost) a message from an announcement channel to every server that follows it")]
    public async Task<string> PublishMessage(
        [Description("Discord announcement channel ID")] string channelId,
        [Description("Discord message ID")] string messageId,
        CancellationToken cancellationToken = default)
    {
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        var message = SnowflakeParser.Require(messageId, nameof(messageId));

        await DiscordErrors.RunAsync(() => rest.CrosspostMessageAsync(channel, message, cancellationToken: cancellationToken));
        return "Message published to the servers that follow this channel.";
    }
}
