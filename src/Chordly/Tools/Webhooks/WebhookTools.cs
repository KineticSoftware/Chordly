using System.ComponentModel;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Images;
using Chordly.Messages;
using Chordly.Webhooks;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Webhooks;

[McpServerToolType]
[ToolGroup("Webhooks")]
public sealed class WebhookTools(RestClient rest, GuildResolver guilds)
{
    /// <summary>
    /// List the webhooks of the whole server, of one channel (channelId), or show one webhook (webhookId). Their secret tokens are not
    /// shown
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="channelId">Only list the webhooks of this channel</param>
    /// <param name="webhookId">Show only this webhook</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_webhooks", Title = "Get webhooks", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageWebhooks)]
    [Description("List the webhooks of the whole server, of one channel (channelId), or show one webhook (webhookId). Their secret tokens are not shown")]
    public async Task<string> GetWebhooks(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Only list the webhooks of this channel")] string? channelId = null,
        [Description("Show only this webhook")] string? webhookId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Optional(channelId, nameof(channelId));
        var one = SnowflakeParser.Optional(webhookId, nameof(webhookId));
        if (channel is not null && one is not null)
        {
            throw new McpException("Give channelId or webhookId, not both.");
        }

        return WebhookText.List(await DiscordErrors.RunAsync<IReadOnlyList<Webhook>>(async () =>
        {
            if (one is { } id)
            {
                return [await WebhookLookup.FindAsync(rest, guild, id, cancellationToken)];
            }

            if (channel is { } only)
            {
                await ChannelDescriptions.GetInGuildAsync(rest, guild, only, cancellationToken);
                return await rest.GetChannelWebhooksAsync(only, cancellationToken: cancellationToken);
            }

            return [.. await rest.GetGuildWebhooksAsync(guild, cancellationToken: cancellationToken)];
        }));
    }

    /// <summary>
    /// Create a webhook (give channelId and name) or edit one (give webhookId and a new name, a new channelId to move it and/or an avatar). The URL
    /// of a new webhook contains its secret token and is shown once, here: anyone with it can post to the channel, so treat it like a
    /// password. Not idempotent when it creates
    /// </summary>
    /// <param name="channelId">Discord channel ID: where to create the webhook, or (when editing) the channel to move it to</param>
    /// <param name="name">Webhook name (up to 80 characters; required when creating)</param>
    /// <param name="webhookId">ID of the webhook to edit. Leave out to create one</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="avatar">The webhook's picture: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty removes it when editing</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_webhook", Title = "Create or edit webhook", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ManageWebhooks)]
    [Description("Create a webhook (give channelId and name) or edit one (give webhookId and a new name, a new channelId to move it and/or an avatar). " +
        "The URL of a new webhook contains its secret token and is shown once, here: anyone with it can post to the channel, so treat it like a password. Not idempotent when it creates")]
    public async Task<string> SaveWebhook(
        [Description("Discord channel ID: where to create the webhook, or (when editing) the channel to move it to")] string? channelId = null,
        [Description("Webhook name (up to 80 characters; required when creating)")] string? name = null,
        [Description("ID of the webhook to edit. Leave out to create one")] string? webhookId = null,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("The webhook's picture: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty removes it when editing")] string? avatar = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Optional(channelId, nameof(channelId));
        var picture = await PictureInput.LoadAsync(avatar, nameof(avatar), "webhook avatars", cancellationToken);
        WebhookStore.CheckName(name);

        if (string.IsNullOrWhiteSpace(webhookId))
        {
            if (channel is not { } target)
            {
                throw new McpException("channelId is required when creating a webhook.");
            }

            ToolArguments.RequireText(name, nameof(name));
            var created = await DiscordErrors.RunAsync(async () =>
            {
                await ChannelDescriptions.GetInGuildAsync(rest, guild, target, cancellationToken);
                return await WebhookStore.CreateAsync(rest, target, name, picture, reason, cancellationToken);
            });

            return WebhookText.Created(created);
        }

        var id = SnowflakeParser.Require(webhookId, nameof(webhookId));
        if (name is null && channel is null && !picture.Given)
        {
            throw new McpException("Nothing to change: give a new name, an avatar or a channelId to move the webhook.");
        }

        var updated = await DiscordErrors.RunAsync(async () =>
        {
            await WebhookLookup.FindAsync(rest, guild, id, cancellationToken);
            if (channel is { } destination)
            {
                await ChannelDescriptions.GetInGuildAsync(rest, guild, destination, cancellationToken);
            }

            return await WebhookStore.ModifyAsync(rest, id, name, channel, picture, reason, cancellationToken);
        });

        return WebhookText.Updated(updated);
    }

    /// <summary>
    /// Delete a webhook
    /// </summary>
    /// <param name="webhookId">Discord webhook ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_webhook", Title = "Delete webhook", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageWebhooks)]
    [Description("Delete a webhook")]
    public async Task<string> DeleteWebhook(
        [Description("Discord webhook ID")] string webhookId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var id = SnowflakeParser.Require(webhookId, nameof(webhookId));

        var webhook = await DiscordErrors.RunAsync(async () =>
        {
            var found = await WebhookLookup.FindAsync(rest, guild, id, cancellationToken);
            await rest.DeleteWebhookAsync(id, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return $"Deleted {webhook.Name} webhook";
    }

    /// <summary>
    /// Posts a message through a webhook. The URL must be a Discord webhook URL
    /// (https://discord.com/api/webhooks/&lt;id&gt;/&lt;token&gt;). Can carry an embed or a poll, use another name and picture for this one
    /// message, be posted into an existing thread (threadId) or start a forum post (threadName)
    /// </summary>
    /// <param name="webhookUrl">Discord webhook link</param>
    /// <param name="message">Message content (max 2000 characters). Optional when an embed or a poll is given</param>
    /// <param name="embed">An embed to attach</param>
    /// <param name="poll">A poll to attach</param>
    /// <param name="username">A name for this one message instead of the webhook's (at most 80 characters)</param>
    /// <param name="avatarUrl">An https address of a picture for this one message instead of the webhook's</param>
    /// <param name="suppressEmbeds">true to send the message without link previews</param>
    /// <param name="silent">true to send the message without notifying anyone</param>
    /// <param name="threadId">Post into this existing thread (the webhook's channel's thread or forum post)</param>
    /// <param name="threadName">In a forum or media channel: start a new post with this title (not together with threadId)</param>
    /// <param name="appliedTagIds">With threadName: tag IDs of the new post, comma-separated</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "send_webhook_message", Title = "Send webhook message", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [RequiresDiscordPermissions(When = "Uses the webhook's own token; no bot permission")]
    [Description("Posts a message through a webhook. The URL must be a Discord webhook URL (https://discord.com/api/webhooks/<id>/<token>). Can carry an embed or a poll, use another name and picture for this one message (username, avatarUrl), be posted into an existing thread (threadId) or start a forum post (threadName, appliedTagIds)")]
    public async Task<string> SendWebhookMessage(
        [Description("Discord webhook link")] string webhookUrl,
        [Description("Message content (max 2000 characters). Optional when an embed or a poll is given")] string? message = null,
        [Description("An embed to attach")] EmbedInput? embed = null,
        [Description("A poll to attach")] PollInput? poll = null,
        [Description("A name for this one message instead of the webhook's (at most 80 characters)")] string? username = null,
        [Description("An https address of a picture for this one message instead of the webhook's")] string? avatarUrl = null,
        [Description("true to send the message without link previews")] bool? suppressEmbeds = null,
        [Description("true to send the message without notifying anyone")] bool? silent = null,
        [Description("Post into this existing thread (the webhook's channel's thread or forum post)")] string? threadId = null,
        [Description("In a forum or media channel: start a new post with this title (not together with threadId)")] string? threadName = null,
        [Description("With threadName: tag IDs of the new post, comma-separated")] string? appliedTagIds = null,
        CancellationToken cancellationToken = default)
    {
        var (id, token) = WebhookUrl.Parse(webhookUrl);
        var thread = SnowflakeParser.Optional(threadId, nameof(threadId));
        var tags = ToolArguments.Ids(appliedTagIds, nameof(appliedTagIds));
        var properties = WebhookPost.Read(message, embed, poll, username, avatarUrl, suppressEmbeds, silent, thread, threadName, tags);

        var sent = await DiscordErrors.RunAsync(
            () => rest.ExecuteWebhookAsync(id, token, properties, wait: true, threadId: thread, cancellationToken: cancellationToken));

        return WebhookText.Sent(sent);
    }
}
