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

/// <summary>Channels of every kind, categories, forums and threads as channels: list, get, save (create or edit), delete, reorder.</summary>
[McpServerToolType]
[ToolGroup("Channels")]
public sealed class ChannelTools(RestClient rest, GuildResolver guilds, IDiscordReads reads)
{
    /// <summary>
    /// List the channels of a server with type, name and ID. Unfiltered, they are in the order of Discord's sidebar: those in no
    /// category, then each category followed by its channels, voice and stage last. Filter by type, by category (parentId) or by part
    /// of the name (case-insensitive). To find a channel by name, pass nameContains. Channels the bot cannot view are missing, because
    /// Discord does not list them
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="type">Only this type: text, announcement, voice, stage, forum, media or category</param>
    /// <param name="parentId">Only the channels inside this category</param>
    /// <param name="nameContains">Only channels whose name contains this text</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "list_channels", Title = "List channels", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions]
    [Description("List the channels of a server with type, name and ID. Unfiltered, they are in the order of Discord's sidebar: those in no category, then each category followed by its channels, voice and stage last. Filter by type, by category (parentId) or by part of the name (case-insensitive). To find a channel by name, pass nameContains. Channels the bot cannot view are missing, because Discord does not list them")]
    public async Task<string> ListChannels(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Only this type: text, announcement, voice, stage, forum, media or category")] string? type = null,
        [Description("Only the channels inside this category")] string? parentId = null,
        [Description("Only channels whose name contains this text")] string? nameContains = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var wanted = string.IsNullOrWhiteSpace(type) ? null : ChannelTypes.FilterLabel(type);
        var parent = ChannelId.Optional(parentId, nameof(parentId));
        var needle = string.IsNullOrWhiteSpace(nameContains) ? null : nameContains.Trim();

        return await DiscordErrors.RunAsync(() => ChannelList.ReadAsync(rest, guild, wanted, parent, needle, cancellationToken));
    }

    /// <summary>
    /// Get one channel, category, forum or thread in detail: settings, permission overwrites, forum tags, the live stage of a stage
    /// channel, and for a thread its owner, state and members
    /// </summary>
    /// <param name="channelId">Channel, category or thread ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_channel", Title = "Get channel", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel)]
    [Description("Get one channel, category, forum or thread in detail: settings, permission overwrites, forum tags, the live stage of a stage channel, and for a thread its owner, state and members")]
    public async Task<string> GetChannel(
        [Description("Channel, category or thread ID")] string channelId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var id = ChannelId.Require(channelId, nameof(channelId));

        return await DiscordErrors.RunAsync(() => ChannelDetails.ReadAsync(rest, reads, guild, id, cancellationToken));
    }

    /// <summary>
    /// Create a channel (leave channelId out, give name and type) or edit one (give channelId and only the fields to change). Types:
    /// text, announcement, voice, stage, forum, media, category. Editing also moves a channel between categories (categoryId, empty
    /// string removes it), renames, sets topic, nsfw, slowmode, bitrate, user limit and region, a voice channel's status line (voiceStatus), a forum's default sort and layout, and
    /// archives, locks or pins a thread or forum post and sets its tags, and a thread's auto-archive time and whether members may add others.
    /// A forum's own settings are its default reaction emoji, default slowmode for new posts, default auto-archive time, tag filter
    /// (defaultTagSetting), whether a post needs a tag (requireTag) and its tags (availableTags). A voice channel's video quality is
    /// videoQualityMode. To re-order many channels at once use reorder_channels. Not idempotent when it creates
    /// </summary>
    /// <param name="channelId">ID of the channel, category or thread to edit. Leave out to create a channel</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="name">Channel name (required when creating)</param>
    /// <param name="type">Type to create: text, announcement, voice, stage, forum, media or category (required when creating; cannot be changed)</param>
    /// <param name="topic">Topic (a forum's post guidelines). An empty string clears it</param>
    /// <param name="nsfw">Whether the channel is NSFW</param>
    /// <param name="slowmode">Seconds a member must wait between messages (0 to 21600; 0 turns slowmode off)</param>
    /// <param name="categoryId">Category ID. When editing, an empty string removes the channel from its category</param>
    /// <param name="position">Position in the channel list</param>
    /// <param name="bitrate">Voice or stage bitrate in bits/s (at least 8000; the maximum depends on the server's boost level)</param>
    /// <param name="userLimit">Voice or stage user limit (0 = unlimited; max 99, and 10000 when editing a stage)</param>
    /// <param name="rtcRegion">Voice region id such as 'us-east'. Empty string selects automatic</param>
    /// <param name="defaultSort">Forum default sort: RECENT_ACTIVITY or CREATION_TIME</param>
    /// <param name="defaultLayout">Forum default layout: LIST_VIEW or GALLERY_VIEW</param>
    /// <param name="archived">Thread or forum post: archive (true) or unarchive (false)</param>
    /// <param name="locked">Thread or forum post: lock (true) or unlock (false)</param>
    /// <param name="pinned">Forum post: pin (true) or unpin (false)</param>
    /// <param name="tagIds">Forum post: comma-separated tag IDs to set (an empty string clears the tags)</param>
    /// <param name="voiceStatus">Voice channel: the status line shown under its name (up to 500 characters; an empty string clears it)</param>
    /// <param name="videoQualityMode">Voice or stage channel: auto or full (720p)</param>
    /// <param name="defaultAutoArchiveDuration">Text, announcement or forum channel: minutes after which its threads archive themselves: 60, 1440, 4320 or 10080</param>
    /// <param name="defaultReactionEmoji">Forum: the emoji offered for reacting to a post (a Unicode character, or name:id for a custom emoji; an empty string clears it)</param>
    /// <param name="defaultThreadSlowmode">Text channel or forum: the slowmode a new thread starts with, in seconds (0 to 21600)</param>
    /// <param name="defaultTagSetting">Forum: whether its tag filter needs all of the selected tags (all) or any of them (any). An empty string puts back Discord's default, any</param>
    /// <param name="requireTag">Forum: whether every new post must have a tag</param>
    /// <param name="availableTags">Forum: change its tags. A tag with an id changes that tag, a tag without one is added, tags you leave out are kept, and delete removes one. At most 20 tags</param>
    /// <param name="invitable">Private thread: whether members can add others (false lets only moderators)</param>
    /// <param name="autoArchiveDuration">Thread: minutes of inactivity after which it archives itself: 60, 1440, 4320 or 10080</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_channel", Title = "Create or edit channel", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageChannels, Optional = Permissions.ViewChannel | Permissions.ManageThreads | Permissions.ReadMessageHistory | Permissions.SetVoiceChannelStatus | Permissions.Connect, When = "Editing a thread or forum post needs Manage Threads (or having started it) instead of Manage Channels, and Read Message History or a permission to send messages there; setting voiceStatus needs Set Voice Channel Status and Connect, and also Manage Channels unless the bot is in the channel")]
    [Description("Create a channel (leave channelId out, give name and type) or edit one (give channelId and only the fields to change). Types: text, announcement, voice, stage, forum, media, category. " +
        "Forum settings: defaultReactionEmoji, defaultThreadSlowmode, defaultAutoArchiveDuration, defaultTagSetting, requireTag and availableTags (a tag with an id changes it, one without is added, delete removes). Thread settings: autoArchiveDuration, invitable. Voice: videoQualityMode. " +
        "Editing also moves a channel between categories (categoryId, empty string removes it), renames, sets topic, nsfw, slowmode, bitrate, user limit and region, a voice channel's status line (voiceStatus), a forum's default sort and layout, and archives, locks or pins a thread or forum post and sets its tags. " +
        "To re-order many channels at once use reorder_channels. Not idempotent when it creates")]
    public async Task<string> SaveChannel(
        [Description("ID of the channel, category or thread to edit. Leave out to create a channel")] string? channelId = null,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Channel name (required when creating)")] string? name = null,
        [Description("Type to create: text, announcement, voice, stage, forum, media or category (required when creating; cannot be changed)")] string? type = null,
        [Description("Topic (a forum's post guidelines). An empty string clears it")] string? topic = null,
        [Description("Whether the channel is NSFW")] bool? nsfw = null,
        [Description("Seconds a member must wait between messages (0 to 21600; 0 turns slowmode off)")] int? slowmode = null,
        [Description("Category ID. When editing, an empty string removes the channel from its category")] string? categoryId = null,
        [Description("Position in the channel list")] int? position = null,
        [Description("Voice or stage bitrate in bits/s (at least 8000; the maximum depends on the server's boost level)")] int? bitrate = null,
        [Description("Voice or stage user limit (0 = unlimited; max 99, and 10000 when editing a stage)")] int? userLimit = null,
        [Description("Voice region id such as 'us-east'. Empty string selects automatic")] string? rtcRegion = null,
        [Description("Forum default sort: RECENT_ACTIVITY or CREATION_TIME")] string? defaultSort = null,
        [Description("Forum default layout: LIST_VIEW or GALLERY_VIEW")] string? defaultLayout = null,
        [Description("Thread or forum post: archive (true) or unarchive (false)")] bool? archived = null,
        [Description("Thread or forum post: lock (true) or unlock (false)")] bool? locked = null,
        [Description("Forum post: pin (true) or unpin (false)")] bool? pinned = null,
        [Description("Forum post: comma-separated tag IDs to set (an empty string clears the tags)")] string? tagIds = null,
        [Description("Voice channel: the status line shown under its name (up to 500 characters; an empty string clears it)")] string? voiceStatus = null,
        [Description("Voice or stage channel: auto or full (720p)")] string? videoQualityMode = null,
        [Description("Text, announcement or forum channel: minutes after which its threads archive themselves: 60, 1440, 4320 or 10080")] int? defaultAutoArchiveDuration = null,
        [Description("Forum: the emoji offered for reacting to a post (a Unicode character, or name:id for a custom emoji; an empty string clears it)")] string? defaultReactionEmoji = null,
        [Description("Text channel or forum: the slowmode a new thread starts with, in seconds (0 to 21600)")] int? defaultThreadSlowmode = null,
        [Description("Forum: whether its tag filter needs all of the selected tags (all) or any of them (any). An empty string puts back Discord's default, any")] string? defaultTagSetting = null,
        [Description("Forum: whether every new post must have a tag")] bool? requireTag = null,
        [Description("Forum: change its tags. A tag with an id changes that tag, a tag without one is added, tags you leave out are kept, and delete removes one. At most 20 tags")] List<ForumTagInput>? availableTags = null,
        [Description("Private thread: whether members can add others (false lets only moderators)")] bool? invitable = null,
        [Description("Thread: minutes of inactivity after which it archives itself: 60, 1440, 4320 or 10080")] int? autoArchiveDuration = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var settings = new ChannelSettings
        {
            Name = name,
            Type = type,
            Topic = topic,
            Nsfw = nsfw,
            Slowmode = slowmode,
            CategoryId = categoryId,
            Position = position,
            Bitrate = bitrate,
            UserLimit = userLimit,
            RtcRegion = rtcRegion,
            DefaultSort = defaultSort,
            DefaultLayout = defaultLayout,
            Archived = archived,
            Locked = locked,
            Pinned = pinned,
            TagIds = tagIds,
            VoiceStatus = voiceStatus,
            VideoQualityMode = videoQualityMode,
            DefaultAutoArchiveDuration = defaultAutoArchiveDuration,
            DefaultReactionEmoji = defaultReactionEmoji,
            DefaultThreadSlowmode = defaultThreadSlowmode,
            DefaultTagSetting = defaultTagSetting,
            RequireTag = requireTag,
            AvailableTags = availableTags,
            Invitable = invitable,
            AutoArchiveDuration = autoArchiveDuration,
        }.Check();

        if (string.IsNullOrWhiteSpace(channelId))
        {
            var properties = settings.ToNewChannel();
            var created = await DiscordErrors.RunAsync(() => ChannelOps.CreateAsync(rest, guild, properties, reason, cancellationToken));
            return ChannelDescriptions.Created(created, properties.Type);
        }

        settings.RequireNoType();
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var (body, parent) = settings.ToPatch();

        var (existing, newName) = await DiscordErrors.RunAsync(async () =>
        {
            var current = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            ChannelFieldRules.Require(current, body, pinned, settings.Tags);
            if (current is GuildThread thread && (pinned is not null || settings.Tags is not null))
            {
                await ChannelOps.ApplyPostFieldsAsync(rest, body, thread, pinned, settings.Tags, cancellationToken);
            }

            settings.ApplyForumSettings(body, current);

            if (voiceStatus is not null)
            {
                await ChannelOps.SetVoiceStatusAsync(rest, current, voiceStatus, reason, cancellationToken);
                if (body.Count == 0)
                {
                    return (current, current.Name);
                }
            }

            return await ChannelOps.PatchAsync(rest, guild, channel, parent, body, reason, check: null, cancellationToken);
        });

        return ChannelDescriptions.Updated(existing, newName, channel);
    }

    /// <summary>
    /// Delete a channel, category, forum or thread. This cannot be undone. Channels inside a deleted category are not deleted; they
    /// become uncategorised
    /// </summary>
    /// <param name="channelId">Channel, category or thread ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_channel", Title = "Delete channel", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ManageChannels, Optional = Permissions.ManageThreads, When = "Deleting a thread or forum post needs Manage Threads instead of Manage Channels")]
    [Description("Delete a channel, category, forum or thread. This cannot be undone. Channels inside a deleted category are not deleted; they become uncategorised")]
    public async Task<string> DeleteChannel(
        [Description("Channel, category or thread ID")] string channelId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = ChannelId.Require(channelId, nameof(channelId));

        var existing = await DiscordErrors.RunAsync(async () =>
        {
            var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            await rest.DeleteChannelAsync(channel.Value, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return ChannelDescriptions.Deleted(existing);
    }

    /// <summary>
    /// Set the position of several channels, and optionally their category, in one call (up to 100; Discord lets only one of them change
    /// category per call). Use save_channel with an empty
    /// categoryId to take a channel out of its category
    /// </summary>
    /// <param name="moves">The channels to place</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "reorder_channels", Title = "Reorder channels", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageChannels)]
    [Description("Set the position of several channels, and optionally their category, in one call (up to 100; Discord lets only one of them change category per call). Use save_channel with an empty categoryId to take a channel out of its category")]
    public async Task<string> ReorderChannels(
        [Description("The channels to place")] ChannelMove[] moves,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var positions = ChannelMove.ToPositions(moves);

        await DiscordErrors.RunAsync(async () =>
        {
            ChannelMove.RequireInGuild(positions, await rest.GetGuildChannelsAsync(guild.Value, cancellationToken: cancellationToken), guild);
            await rest.ModifyGuildChannelPositionsAsync(guild.Value, positions, ToolArguments.Reason(reason), cancellationToken);
        });

        return $"Moved {positions.Length.ToString(CultureInfo.InvariantCulture)} channels.";
    }
}
