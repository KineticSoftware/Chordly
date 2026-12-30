using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Channels;

/// <summary>Live stages and following an announcement channel.</summary>
[McpServerToolType]
[ToolGroup("Channels")]
public sealed class StageTools(RestClient rest, GuildResolver guilds)
{
    /// <summary>
    /// Start a live stage in a stage channel, or change the topic or privacy of the one that is running. The stage ends with
    /// end_stage_instance
    /// </summary>
    /// <param name="channelId">Stage channel ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="topic">Stage topic (1-120 characters; required to start one)</param>
    /// <param name="privacy">'guild_only' (default) or 'public' (deprecated by Discord)</param>
    /// <param name="sendStartNotification">When starting, notify @everyone (the bot needs Mention Everyone)</param>
    /// <param name="eventId">When starting, link a scheduled event</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "set_stage_instance", Title = "Start or edit a live stage", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.Connect | Permissions.ManageChannels | Permissions.MuteUsers | Permissions.MoveUsers)]
    [Description("Start a live stage in a stage channel, or change the topic or privacy of the one that is running. The stage ends with end_stage_instance")]
    public async Task<string> SetStageInstance(
        [Description("Stage channel ID")] string channelId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Stage topic (1-120 characters; required to start one)")] string? topic = null,
        [Description("'guild_only' (default) or 'public' (deprecated by Discord)")] string? privacy = null,
        [Description("When starting, notify @everyone (the bot needs Mention Everyone)")] bool? sendStartNotification = null,
        [Description("When starting, link a scheduled event")] string? eventId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var level = StageSettings.ParsePrivacy(privacy);
        var linked = ScheduledEventId.Optional(eventId, nameof(eventId));
        StageSettings.CheckTopic(topic);

        var (stage, created) = await DiscordErrors.RunAsync(async () =>
        {
            await ChannelOps.RequireStageChannelAsync(rest, guild, channel, cancellationToken);
            var running = await ChannelOps.FindStageAsync(rest, channel, cancellationToken);

            if (running is null)
            {
                if (string.IsNullOrWhiteSpace(topic))
                {
                    throw new McpException("topic is required to start a stage.");
                }

                return (await rest.CreateStageInstanceAsync(
                    new StageInstanceProperties(channel.Value, topic.Trim()) { PrivacyLevel = level, SendStartNotification = sendStartNotification, GuildScheduledEventId = linked?.Value },
                    ToolArguments.Reason(reason),
                    cancellationToken), true);
            }

            if (topic is null && level is null)
            {
                throw new McpException("A stage is already live: give a topic or privacy to change it.");
            }

            return (await rest.ModifyStageInstanceAsync(channel.Value, o => { o.Topic = topic?.Trim(); o.PrivacyLevel = level; }, ToolArguments.Reason(reason), cancellationToken), false);
        });

        return $"{(created ? "Started" : "Updated")} the stage in channel {channelId.Trim()}: {stage.Topic} ({stage.PrivacyLevel})";
    }

    /// <summary>
    /// End the live stage of a stage channel
    /// </summary>
    /// <param name="channelId">Stage channel ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "end_stage_instance", Title = "End a live stage", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.Connect | Permissions.ManageChannels | Permissions.MuteUsers | Permissions.MoveUsers)]
    [Description("End the live stage of a stage channel")]
    public async Task<string> EndStageInstance(
        [Description("Stage channel ID")] string channelId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = ChannelId.Require(channelId, nameof(channelId));

        await DiscordErrors.RunAsync(async () =>
        {
            await ChannelOps.RequireStageChannelAsync(rest, guild, channel, cancellationToken);
            await rest.DeleteStageInstanceAsync(channel.Value, ToolArguments.Reason(reason), cancellationToken);
        });

        return $"Ended the stage in channel {channelId.Trim()}.";
    }

    /// <summary>
    /// Make an announcement channel's published messages arrive in another channel of this server (a webhook is created there). Each call
    /// adds one follow
    /// </summary>
    /// <param name="channelId">Announcement channel to follow (it can be in another server the bot can see)</param>
    /// <param name="targetChannelId">Channel of this server that receives the published messages</param>
    /// <param name="guildId">Discord server ID of the target channel (optional if a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "follow_announcement_channel", Title = "Follow announcement channel", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ManageWebhooks, When = "Manage Webhooks is needed in the channel that receives the posts")]
    [Description("Make an announcement channel's published messages arrive in another channel of this server (a webhook is created there). Each call adds one follow")]
    public async Task<string> FollowAnnouncementChannel(
        [Description("Announcement channel to follow (it can be in another server the bot can see)")] string channelId,
        [Description("Channel of this server that receives the published messages")] string targetChannelId,
        [Description("Discord server ID of the target channel (optional if a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var source = ChannelId.Require(channelId, nameof(channelId));
        var target = ChannelId.Require(targetChannelId, nameof(targetChannelId));

        var followed = await DiscordErrors.RunAsync(async () =>
        {
            await ChannelDescriptions.GetInGuildAsync(rest, guild, target, cancellationToken);
            return await rest.FollowAnnouncementGuildChannelAsync(source.Value, target.Value, cancellationToken: cancellationToken);
        });

        return $"Channel {channelId.Trim()} is now followed in channel {targetChannelId.Trim()} (webhook ID: {followed.WebhookId.ToString(CultureInfo.InvariantCulture)}).";
    }
}
