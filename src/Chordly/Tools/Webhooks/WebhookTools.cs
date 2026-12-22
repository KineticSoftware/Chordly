using System.ComponentModel;
using System.Globalization;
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

        var webhooks = await DiscordErrors.RunAsync<IReadOnlyList<Webhook>>(async () =>
        {
            if (one is { } id)
            {
                return [await FindAsync(guild, id, cancellationToken)];
            }

            if (channel is { } only)
            {
                await ChannelDescriptions.GetInGuildAsync(rest, guild, only, cancellationToken);
                return await rest.GetChannelWebhooksAsync(only, cancellationToken: cancellationToken);
            }

            return [.. await rest.GetGuildWebhooksAsync(guild, cancellationToken: cancellationToken)];
        });

        return webhooks.Count == 0
            ? "No webhooks found"
            : $"**Retrieved {webhooks.Count.ToString(CultureInfo.InvariantCulture)} webhooks:**\n"
              + string.Join('\n', webhooks.Select(w => $"- (ID: {w.Id.ToString(CultureInfo.InvariantCulture)}) **[{w.Name}]** {WebhookUrl.Masked(w.Id)}"
                  + (w.ChannelId is { } c ? $" | Channel: {c.ToString(CultureInfo.InvariantCulture)}" : string.Empty)));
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
        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
            if (name.Trim().Length > 80)
            {
                throw new McpException("name must be at most 80 characters.");
            }
        }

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
                return await rest.CreateWebhookAsync(target, new WebhookProperties(name.Trim()) { Avatar = picture.Given && !picture.Image.Data.IsEmpty ? picture.Image : null }, ToolArguments.Reason(reason), cancellationToken);
            });

            return $"Created {created.Name} webhook (ID: {created.Id.ToString(CultureInfo.InvariantCulture)}): https://discord.com/api/webhooks/{created.Id.ToString(CultureInfo.InvariantCulture)}/{created.Token}";
        }

        var id = SnowflakeParser.Require(webhookId, nameof(webhookId));
        if (name is null && channel is null && !picture.Given)
        {
            throw new McpException("Nothing to change: give a new name, an avatar or a channelId to move the webhook.");
        }

        var updated = await DiscordErrors.RunAsync(async () =>
        {
            await FindAsync(guild, id, cancellationToken);
            if (channel is { } destination)
            {
                await ChannelDescriptions.GetInGuildAsync(rest, guild, destination, cancellationToken);
            }

            return await rest.ModifyWebhookAsync(
                id,
                options =>
                {
                    options.Name = name?.Trim();
                    options.ChannelId = channel;
                    options.Avatar = picture.ForNetCord;
                },
                ToolArguments.Reason(reason),
                cancellationToken);
        });

        return $"Updated {updated.Name} webhook (ID: {updated.Id.ToString(CultureInfo.InvariantCulture)}): {WebhookUrl.Masked(updated.Id)}";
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
            var found = await FindAsync(guild, id, cancellationToken);
            await rest.DeleteWebhookAsync(id, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return $"Deleted {webhook.Name} webhook";
    }

    /// <summary>Fetches a webhook and checks it belongs to the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="id">ID of the webhook.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The webhook.</returns>
    private async Task<Webhook> FindAsync(ulong guild, ulong id, CancellationToken cancellationToken)
    {
        var found = await rest.GetWebhookAsync(id, cancellationToken: cancellationToken);
        return found.GuildId is { } owner && owner != guild ? throw new McpException($"Webhook {id} was not found in server {guild}.") : found;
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
        if (string.IsNullOrWhiteSpace(message) && embed is null && poll is null)
        {
            throw new McpException("Give message, an embed or a poll.");
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            ToolArguments.RequireMessageLength(message, nameof(message));
        }

        if (username is { Length: > 80 })
        {
            throw new McpException($"username is {username.Length} characters; Discord allows at most 80.");
        }

        if (thread is not null && !string.IsNullOrWhiteSpace(threadName))
        {
            throw new McpException("Give threadId (post into a thread) or threadName (start a forum post), not both.");
        }

        if (tags.Length > 0 && string.IsNullOrWhiteSpace(threadName))
        {
            throw new McpException("appliedTagIds only goes with threadName, because tags belong to a new forum post.");
        }

        var properties = new WebhookMessageProperties
        {
            Content = string.IsNullOrWhiteSpace(message) ? null : message,
            Username = string.IsNullOrWhiteSpace(username) ? null : username.Trim(),
            AvatarUrl = EmbedInput.HttpsOrNull(avatarUrl, nameof(avatarUrl)),
            Embeds = embed is null ? null : [embed.ToProperties()],
            Poll = poll?.ToProperties(),
            Flags = SendOptions.Flags(suppressEmbeds, silent),
            ThreadName = string.IsNullOrWhiteSpace(threadName) ? null : threadName.Trim(),
            AppliedTags = tags.Length == 0 ? null : tags,
            AllowedMentions = Mentions.UsersOnly(),
        };

        var sent = await DiscordErrors.RunAsync(
            () => rest.ExecuteWebhookAsync(id, token, properties, wait: true, threadId: thread, cancellationToken: cancellationToken));

        return sent is null
            ? "Message sent successfully."
            : $"Message sent successfully. Message ID: {sent.Id.ToString(CultureInfo.InvariantCulture)} in channel {sent.ChannelId.ToString(CultureInfo.InvariantCulture)}";
    }
}
