using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Emojis;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Channels;

/// <summary>Channels of every kind, categories, forums and threads as channels: list, get, save (create or edit), delete, reorder.</summary>
[McpServerToolType]
[ToolGroup("Channels")]
public sealed class ChannelTools(RestClient rest, GuildResolver guilds)
{
    private const int MaxSlowmodeSeconds = 21600;
    private const int MinBitrate = 8000;
    private const int MaxUserLimit = 99;
    private const int MaxVoiceStatus = 500;
    private const int MaxMoves = 100;
    private const int MaxThreadMembersShown = 50;

    /// <summary>
    /// List the channels of a server in position order, with type, name and ID. Filter by type, by category (parentId) or by part of the
    /// name (case-insensitive). To find a channel by name, pass nameContains
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="type">Only this type: text, announcement, voice, stage, forum, media or category</param>
    /// <param name="parentId">Only the channels inside this category</param>
    /// <param name="nameContains">Only channels whose name contains this text</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "list_channels", Title = "List channels", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions]
    [Description("List the channels of a server in position order, with type, name and ID. Filter by type, by category (parentId) or by part of the name (case-insensitive). To find a channel by name, pass nameContains")]
    public async Task<string> ListChannels(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Only this type: text, announcement, voice, stage, forum, media or category")] string? type = null,
        [Description("Only the channels inside this category")] string? parentId = null,
        [Description("Only channels whose name contains this text")] string? nameContains = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var wanted = string.IsNullOrWhiteSpace(type) ? null : TypeLabel(type);
        var parent = SnowflakeParser.Optional(parentId, nameof(parentId));
        var needle = string.IsNullOrWhiteSpace(nameContains) ? null : nameContains.Trim();

        var channels = await DiscordErrors.RunAsync(() => rest.GetGuildChannelsAsync(guild, cancellationToken: cancellationToken));
        if (parent is { } category && channels.OfType<CategoryGuildChannel>().All(c => c.Id != category))
        {
            throw new McpException($"Category {category} was not found in server {guild}.");
        }

        List<IGuildChannel> matches = [.. channels.Where(c =>
            (wanted is null || ChannelDescriptions.TypeName(c) == wanted)
            && (parent is null || ChannelDescriptions.ParentIdOf(c) == parent)
            && (needle is null || c.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)))];

        return matches.Count == 0
            ? (channels.Count == 0 ? "The server has no channels." : "No channels match.")
            : ChannelDescriptions.List(matches);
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
        var id = SnowflakeParser.Require(channelId, nameof(channelId));

        var sb = new StringBuilder();
        await DiscordErrors.RunAsync(async () =>
        {
            var channel = await ChannelDescriptions.GetInGuildAsync(rest, guild, id, cancellationToken);
            sb.Append(ChannelDescriptions.Info(channel));

            if (channel is ForumGuildChannel forum)
            {
                sb.Append(CultureInfo.InvariantCulture, $"\nTags ({forum.AvailableTags.Count}):\n{ChannelDescriptions.TagLines(forum)}");
            }

            if (channel.PermissionOverwrites.Count > 0)
            {
                var names = channel.PermissionOverwrites.Values.Any(o => o.Type == PermissionOverwriteType.Role)
                    ? (await rest.GetGuildRolesAsync(guild, cancellationToken: cancellationToken)).ToDictionary(r => r.Id, r => r.Name)
                    : [];
                sb.Append(CultureInfo.InvariantCulture, $"\nPermission overwrites ({channel.PermissionOverwrites.Count}):\n");
                OverwriteText.Append(sb, channel.PermissionOverwrites.Values, names);
            }

            if (channel is StageGuildChannel)
            {
                await AppendStageAsync(sb, id, cancellationToken);
            }

            if (channel is GuildThread)
            {
                await AppendThreadMembersAsync(sb, id, cancellationToken);
            }
        });

        return sb.ToString();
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
    /// <param name="userLimit">Voice user limit (0 = unlimited, max 99)</param>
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
    /// <param name="defaultTagSetting">Forum: whether its tag filter needs all of the selected tags (all) or any of them (any). An empty string clears it</param>
    /// <param name="requireTag">Forum: whether every new post must have a tag</param>
    /// <param name="availableTags">Forum: change its tags. A tag with an id changes that tag, a tag without one is added, tags you leave out are kept, and delete removes one. At most 20 tags</param>
    /// <param name="invitable">Private thread: whether members can add others (false lets only moderators)</param>
    /// <param name="autoArchiveDuration">Thread: minutes of inactivity after which it archives itself: 60, 1440, 4320 or 10080</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_channel", Title = "Create or edit channel", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageChannels, Optional = Permissions.ViewChannel | Permissions.ManageThreads | Permissions.SetVoiceChannelStatus | Permissions.Connect, When = "Editing a thread or forum post needs Manage Threads (or having started it) instead of Manage Channels; setting voiceStatus needs Set Voice Channel Status and Connect")]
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
        [Description("Voice user limit (0 = unlimited, max 99)")] int? userLimit = null,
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
        [Description("Forum: whether its tag filter needs all of the selected tags (all) or any of them (any). An empty string clears it")] string? defaultTagSetting = null,
        [Description("Forum: whether every new post must have a tag")] bool? requireTag = null,
        [Description("Forum: change its tags. A tag with an id changes that tag, a tag without one is added, tags you leave out are kept, and delete removes one. At most 20 tags")] List<ForumTagInput>? availableTags = null,
        [Description("Private thread: whether members can add others (false lets only moderators)")] bool? invitable = null,
        [Description("Thread: minutes of inactivity after which it archives itself: 60, 1440, 4320 or 10080")] int? autoArchiveDuration = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        if (voiceStatus is { Length: > MaxVoiceStatus })
        {
            throw new McpException($"voiceStatus can be at most {MaxVoiceStatus} characters.");
        }

        ToolArguments.OptionalRange(slowmode, 0, MaxSlowmodeSeconds, nameof(slowmode));
        ToolArguments.OptionalRange(position, 0, int.MaxValue, nameof(position));
        ToolArguments.OptionalRange(userLimit, 0, MaxUserLimit, nameof(userLimit));
        CheckBitrate(bitrate);
        var sort = defaultSort is null ? (SortOrderType?)null : ParseSort(defaultSort);
        var layout = defaultLayout is null ? (ForumLayoutType?)null : ParseLayout(defaultLayout);
        var tags = tagIds is null ? null : ParseTags(tagIds);
        var quality = videoQualityMode is null ? (VideoQualityMode?)null : ToolArguments.Choice(videoQualityMode, nameof(videoQualityMode), ("auto", VideoQualityMode.Auto), ("full", VideoQualityMode.Full), ("720p", VideoQualityMode.Full));
        var archiveMinutes = ArchiveMinutes(defaultAutoArchiveDuration, nameof(defaultAutoArchiveDuration));
        var threadArchiveMinutes = ArchiveMinutes(autoArchiveDuration, nameof(autoArchiveDuration));
        ToolArguments.OptionalRange(defaultThreadSlowmode, 0, MaxSlowmodeSeconds, nameof(defaultThreadSlowmode));
        var reactionEmoji = defaultReactionEmoji is null ? (DefaultEmoji?)null : ParseDefaultEmoji(defaultReactionEmoji);
        var tagSetting = defaultTagSetting is null ? null : (string.IsNullOrWhiteSpace(defaultTagSetting)
            ? string.Empty
            : ToolArguments.Choice(defaultTagSetting, nameof(defaultTagSetting), ("all", "match_all"), ("match_all", "match_all"), ("any", "match_some"), ("some", "match_some"), ("match_some", "match_some")));
        ForumTagInput.Check(availableTags);

        if (string.IsNullOrWhiteSpace(channelId))
        {
            if (archived is not null || locked is not null || pinned is not null || tags is not null || invitable is not null || autoArchiveDuration is not null)
            {
                throw new McpException("archived, locked, pinned, tagIds, invitable and autoArchiveDuration apply to an existing thread or forum post; to start one use create_thread.");
            }

            if (requireTag is not null || tagSetting is not null)
            {
                throw new McpException("requireTag and defaultTagSetting apply to an existing forum; create the forum first, then set them.");
            }

            if (voiceStatus is not null)
            {
                throw new McpException("voiceStatus applies to an existing voice channel; create the channel first, then set it.");
            }

            return await CreateAsync(
                guild, name, type, topic, nsfw, slowmode, categoryId, position, bitrate, userLimit, rtcRegion, sort, layout,
                new ForumDefaults(quality, archiveMinutes, reactionEmoji, defaultThreadSlowmode, availableTags), cancellationToken);
        }

        if (type is not null)
        {
            throw new McpException("type cannot be changed on an existing channel. Leave it out to edit.");
        }

        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        JsonObject body = ChannelOps.Patch(name, topic, nsfw, slowmode, position);
        body.Set("bitrate", bitrate);

        body.Set("user_limit", userLimit);

        if (rtcRegion is not null)
        {
            body["rtc_region"] = string.IsNullOrWhiteSpace(rtcRegion) ? null : rtcRegion.Trim();
        }

        body.Set("default_sort_order", (int?)sort);

        body.Set("default_forum_layout", (int?)layout);

        body.Set("archived", archived);

        body.Set("locked", locked);

        body.Set("video_quality_mode", (int?)quality);

        body.Set("default_auto_archive_duration", archiveMinutes);

        if (reactionEmoji is not null)
        {
            body["default_reaction_emoji"] = reactionEmoji.Value.Clear
                ? null
                : new JsonObject
                {
                    ["emoji_id"] = reactionEmoji.Value.Id?.ToString(CultureInfo.InvariantCulture),
                    ["emoji_name"] = reactionEmoji.Value.Name,
                };
        }

        body.Set("default_thread_rate_limit_per_user", defaultThreadSlowmode);

        if (tagSetting is not null)
        {
            body["default_tag_setting"] = tagSetting.Length == 0 ? null : tagSetting;
        }

        body.Set("invitable", invitable);

        body.Set("auto_archive_duration", threadArchiveMinutes);

        var parent = ChannelOps.ApplyCategory(body, categoryId, nameof(categoryId));
        if (body.Count == 0 && pinned is null && tags is null && voiceStatus is null && requireTag is null && availableTags is null)
        {
            throw new McpException("Nothing to change: give at least one field to update.");
        }

        var (existing, newName) = await DiscordErrors.RunAsync(async () =>
        {
            var current = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            RequireFieldsFit(current, body, pinned, tags);
            if (current is GuildThread thread && (pinned is not null || tags is not null))
            {
                await ApplyPostFieldsAsync(body, thread, pinned, tags, cancellationToken);
            }

            if (requireTag is not null || availableTags is not null)
            {
                if (current is not ForumGuildChannel forum)
                {
                    throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; requireTag and availableTags only apply to a forum.");
                }

                if (requireTag is { } mustTag)
                {
                    body["flags"] = (int)(mustTag ? forum.Flags | ChannelFlags.RequireTag : forum.Flags & ~ChannelFlags.RequireTag);
                }

                if (availableTags is not null)
                {
                    body["available_tags"] = ForumTagInput.Merge(forum, availableTags);
                }
            }

            if (voiceStatus is not null)
            {
                await SetVoiceStatusAsync(current, voiceStatus, reason, cancellationToken);
                if (body.Count == 0)
                {
                    return (current, current.Name);
                }
            }

            return await ChannelOps.PatchAsync(rest, guild, channel, parent, body, reason, check: null, cancellationToken);
        });

        return $"Updated {ChannelDescriptions.TypeName(existing).ToLowerInvariant()} channel: {newName} (ID: {channel.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>Sets or clears the status line of a voice channel.</summary>
    /// <param name="channel">The channel, which must be a voice channel.</param>
    /// <param name="status">The new status; an empty string clears it.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task SetVoiceStatusAsync(IGuildChannel channel, string status, string? reason, CancellationToken cancellationToken)
    {
        if (channel is not VoiceGuildChannel)
        {
            throw new McpException($"Channel {channel.Id} is not a voice channel, so it has no status line.");
        }

        await rest.SetVoiceGuildChannelStatusAsync(channel.Id, new VoiceGuildChannelStatusProperties { Status = status }, ToolArguments.Reason(reason), cancellationToken);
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
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));

        var existing = await DiscordErrors.RunAsync(async () =>
        {
            var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            await rest.DeleteChannelAsync(channel, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return existing is CategoryGuildChannel
            ? $"Deleted category: {existing.Name}"
            : $"Deleted {ChannelDescriptions.TypeName(existing)} channel: {existing.Name}";
    }

    /// <summary>
    /// Set the position of several channels, and optionally their category, in one call (up to 100). Use save_channel with an empty
    /// categoryId to take a channel out of its category
    /// </summary>
    /// <param name="moves">The channels to place</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "reorder_channels", Title = "Reorder channels", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageChannels)]
    [Description("Set the position of several channels, and optionally their category, in one call (up to 100). Use save_channel with an empty categoryId to take a channel out of its category")]
    public async Task<string> ReorderChannels(
        [Description("The channels to place")] ChannelMove[] moves,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        if (moves is not { Length: > 0 and <= MaxMoves })
        {
            throw new McpException($"moves must list 1 to {MaxMoves} channels.");
        }

        var positions = new GuildChannelPositionProperties[moves.Length];
        for (var i = 0; i < moves.Length; i++)
        {
            var move = moves[i] ?? throw new McpException($"moves[{i}] is empty.");
            ToolArguments.OptionalRange(move.Position, 0, int.MaxValue, $"moves[{i}].position");
            if (move.Position is null && string.IsNullOrWhiteSpace(move.ParentId))
            {
                throw new McpException($"moves[{i}] needs a position, a parentId or both.");
            }

            positions[i] = new GuildChannelPositionProperties(SnowflakeParser.Require(move.ChannelId, $"moves[{i}].channelId"))
            {
                Position = move.Position,
                ParentId = SnowflakeParser.Optional(move.ParentId, $"moves[{i}].parentId"),
                LockPermissions = move.LockPermissions,
            };
        }

        await DiscordErrors.RunAsync(async () =>
        {
            var known = (await rest.GetGuildChannelsAsync(guild, cancellationToken: cancellationToken)).Select(c => c.Id).ToHashSet();
            foreach (var p in positions)
            {
                if (!known.Contains(p.Id))
                {
                    throw new McpException($"Channel {p.Id} was not found in server {guild}.");
                }
            }

            await rest.ModifyGuildChannelPositionsAsync(guild, positions, ToolArguments.Reason(reason), cancellationToken);
        });

        return $"Moved {positions.Length.ToString(CultureInfo.InvariantCulture)} channels.";
    }

    /// <summary>Creates a channel of the given kind after checking the options that kind accepts.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="name">The channel name.</param>
    /// <param name="type">The kind of channel (text, voice, forum and so on).</param>
    /// <param name="topic">The topic, or null.</param>
    /// <param name="nsfw">Whether the channel is age-restricted, or null.</param>
    /// <param name="slowmode">Slow mode in seconds, or null.</param>
    /// <param name="categoryId">The category to put it in, or null.</param>
    /// <param name="position">The position, or null.</param>
    /// <param name="bitrate">Voice bitrate, or null.</param>
    /// <param name="userLimit">Voice user limit, or null.</param>
    /// <param name="rtcRegion">Voice region, or null.</param>
    /// <param name="sort">Forum sort order, or null.</param>
    /// <param name="layout">Forum layout, or null.</param>
    /// <param name="defaults">Video quality, thread defaults, reaction emoji and tags to give the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> CreateAsync(
        ulong guild, string? name, string? type, string? topic, bool? nsfw, int? slowmode, string? categoryId, int? position,
        int? bitrate, int? userLimit, string? rtcRegion, SortOrderType? sort, ForumLayoutType? layout, ForumDefaults defaults, CancellationToken cancellationToken)
    {
        ToolArguments.RequireText(name, nameof(name));
        if (string.IsNullOrWhiteSpace(type))
        {
            throw new McpException("type is required when creating a channel: text, announcement, voice, stage, forum, media or category.");
        }

        var kind = ParseType(type);
        var parent = SnowflakeParser.Optional(categoryId, nameof(categoryId));
        if (kind == ChannelType.CategoryChannel && parent is not null)
        {
            throw new McpException("A category cannot be put inside another category.");
        }

        var created = await DiscordErrors.RunAsync(() => ChannelOps.CreateAsync(
            rest,
            guild,
            new GuildChannelProperties(name.Trim(), kind)
            {
                ParentId = parent,
                Topic = topic,
                Nsfw = nsfw,
                Slowmode = slowmode,
                Position = position,
                Bitrate = bitrate,
                UserLimit = userLimit,
                RtcRegion = string.IsNullOrWhiteSpace(rtcRegion) ? null : rtcRegion.Trim(),
                DefaultSortOrder = sort,
                DefaultForumLayout = layout,
                VideoQualityMode = defaults.VideoQuality,
                DefaultAutoArchiveDuration = defaults.ArchiveMinutes is { } minutes ? (ThreadArchiveDuration)minutes : null,
                DefaultThreadSlowmode = defaults.ThreadSlowmode,
                DefaultReactionEmoji = defaults.ReactionEmoji is { Clear: false } emoji ? (emoji.Id is { } emojiId ? EmojiProperties.Custom(emojiId) : EmojiProperties.Standard(emoji.Name!)) : null,
                AvailableTags = defaults.Tags is null ? null : ForumTagInput.ForCreate(defaults.Tags),
            },
            cancellationToken), nameof(SaveChannel));

        return kind == ChannelType.CategoryChannel
            ? $"Created new category: {created.Name} (ID: {created.Id.ToString(CultureInfo.InvariantCulture)})"
            : ChannelOps.CreatedLine(ChannelDescriptions.TypeName(created).ToLowerInvariant() + " channel", created);
    }

    /// <summary>Adds the pinned flag and tags of a forum post to an edit body after checking the tags exist.</summary>
    /// <param name="body">The edit body being built.</param>
    /// <param name="thread">The post being edited.</param>
    /// <param name="pinned">Whether to pin or unpin it, or null.</param>
    /// <param name="tags">The tag IDs to set, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task ApplyPostFieldsAsync(JsonObject body, GuildThread thread, bool? pinned, List<ulong>? tags, CancellationToken cancellationToken)
    {
        if (pinned is { } pin)
        {
            body["flags"] = (int)(pin ? thread.Flags | ChannelFlags.Pinned : thread.Flags & ~ChannelFlags.Pinned);
        }

        if (tags is not null)
        {
            var parent = await ChannelDescriptions.GetInGuildAsync(rest, thread.GuildId, thread.ParentId, cancellationToken);
            if (parent is not ForumGuildChannel forum)
            {
                throw new McpException($"Thread {thread.Id} is not a forum post, so it has no tags.");
            }

            RequireKnownTags(forum, tags);
            body["applied_tags"] = new JsonArray([.. tags.Select(t => (JsonNode)JsonValue.Create(t.ToString(CultureInfo.InvariantCulture))!)]);
        }
    }

    /// <summary>Refuses a field that does not exist on this kind of channel instead of letting Discord ignore it silently.</summary>
    /// <param name="current">The channel being edited.</param>
    /// <param name="body">The edit body.</param>
    /// <param name="pinned">The pinned setting, or null.</param>
    /// <param name="tags">The tag IDs, or null.</param>
    private static void RequireFieldsFit(IGuildChannel current, JsonObject body, bool? pinned, List<ulong>? tags)
    {
        var isThread = current is GuildThread;
        if (!isThread && (body.ContainsKey("archived") || body.ContainsKey("locked") || pinned is not null || tags is not null))
        {
            throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; archived, locked, pinned and tagIds only apply to a thread or forum post.");
        }

        if (isThread && (body.ContainsKey("parent_id") || body.ContainsKey("position")))
        {
            throw new McpException($"Channel {current.Id} is a thread; categoryId and position do not apply to it.");
        }

        if (current is not VoiceGuildChannel && (body.ContainsKey("bitrate") || body.ContainsKey("user_limit") || body.ContainsKey("rtc_region")))
        {
            throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; bitrate, userLimit and rtcRegion only apply to a voice or stage channel.");
        }

        if (current is not ForumGuildChannel && (body.ContainsKey("default_sort_order") || body.ContainsKey("default_forum_layout")))
        {
            throw new McpException($"Channel {current.Id} is not a forum; defaultSort and defaultLayout only apply to forums.");
        }

        if (current is not ForumGuildChannel && (body.ContainsKey("default_reaction_emoji") || body.ContainsKey("default_tag_setting")))
        {
            throw new McpException($"Channel {current.Id} is not a forum; defaultReactionEmoji and defaultTagSetting only apply to forums.");
        }

        if (current is not VoiceGuildChannel && body.ContainsKey("video_quality_mode"))
        {
            throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; videoQualityMode only applies to a voice or stage channel.");
        }

        if (current is not ForumGuildChannel && (current is not TextGuildChannel || current is GuildThread || current is IVoiceGuildChannel)
            && (body.ContainsKey("default_auto_archive_duration") || body.ContainsKey("default_thread_rate_limit_per_user")))
        {
            throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; defaultAutoArchiveDuration and defaultThreadSlowmode only apply to a text, announcement or forum channel.");
        }

        if (current is not GuildThread && (body.ContainsKey("invitable") || body.ContainsKey("auto_archive_duration")))
        {
            throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; invitable and autoArchiveDuration only apply to a thread.");
        }

        if (body.ContainsKey("invitable") && current is not PrivateGuildThread)
        {
            throw new McpException($"Thread {current.Id} is a public thread; invitable only applies to a private thread.");
        }
    }

    /// <summary>Adds the live stage, if there is one, to a channel's description.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="channel">ID of the stage channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task AppendStageAsync(StringBuilder sb, ulong channel, CancellationToken cancellationToken)
    {
        try
        {
            var stage = await rest.GetStageInstanceAsync(channel, cancellationToken: cancellationToken);
            sb.Append(CultureInfo.InvariantCulture, $"\nLive stage: {stage.Topic} ({stage.PrivacyLevel})");
        }
        catch (RestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            sb.Append("\nNo live stage.");
        }
    }

    /// <summary>Adds the first members of a thread to its description.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="thread">ID of the thread.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task AppendThreadMembersAsync(StringBuilder sb, ulong thread, CancellationToken cancellationToken)
    {
        try
        {
            var members = await rest.GetGuildThreadUsersAsync(thread).Take(MaxThreadMembersShown).ToListAsync(cancellationToken);
            sb.Append(CultureInfo.InvariantCulture, $"\nThread members ({members.Count}{(members.Count == MaxThreadMembersShown ? "+" : string.Empty)}): ")
                .AppendJoin(", ", members.Select(m => m.Id.ToString(CultureInfo.InvariantCulture)));
        }
        catch (RestException)
        {
            sb.Append("\n(Thread members could not be listed.)");
        }
    }

    /// <summary>Turns a channel type word (text, voice, news, forum...) into the channel type.</summary>
    /// <param name="type">The word.</param>
    /// <returns>The channel type.</returns>
    private static ChannelType ParseType(string type) => type.Trim().ToLowerInvariant() switch
    {
        "text" => ChannelType.TextGuildChannel,
        "announcement" or "news" => ChannelType.AnnouncementGuildChannel,
        "voice" => ChannelType.VoiceGuildChannel,
        "stage" => ChannelType.StageGuildChannel,
        "forum" => ChannelType.ForumGuildChannel,
        "media" => ChannelType.MediaForumGuildChannel,
        "category" => ChannelType.CategoryChannel,
        _ => throw new McpException("type must be one of: text, announcement, voice, stage, forum, media, category."),
    };

    /// <summary>The <see cref="ChannelDescriptions.TypeName"/> label of a type given as a filter.</summary>
    /// <param name="type">The channel type word.</param>
    /// <returns>The upper-case label.</returns>
    private static string TypeLabel(string type) => type.Trim().ToLowerInvariant() switch
    {
        "text" => "TEXT",
        "announcement" or "news" => "NEWS",
        "voice" => "VOICE",
        "stage" => "STAGE",
        "forum" => "FORUM",
        "media" => "MEDIA",
        "category" => "CATEGORY",
        "thread" => "THREAD",
        _ => throw new McpException("type must be one of: text, announcement, voice, stage, forum, media, category."),
    };

    /// <summary>Refuses a voice bitrate below Discord's minimum.</summary>
    /// <param name="bitrate">The bitrate, or null.</param>
    private static void CheckBitrate(int? bitrate)
    {
        if (bitrate is { } value && value < MinBitrate)
        {
            throw new McpException($"bitrate must be at least {MinBitrate} bits/s.");
        }
    }

    /// <summary>Parses a comma-separated list of forum tag IDs.</summary>
    /// <param name="tagIds">The comma-separated IDs, or null.</param>
    /// <returns>The tag IDs.</returns>
    internal static List<ulong> ParseTags(string? tagIds)
    {
        List<ulong> tags = [];
        foreach (var word in ToolArguments.EnumerateWords(tagIds))
        {
            tags.Add(SnowflakeParser.Require(word, "tagIds"));
        }

        return tags;
    }

    /// <summary>Refuses tag IDs the forum does not have.</summary>
    /// <param name="forum">The forum channel.</param>
    /// <param name="tags">The tag IDs.</param>
    internal static void RequireKnownTags(ForumGuildChannel forum, IEnumerable<ulong> tags)
    {
        var unknown = tags.Where(t => forum.AvailableTags.All(a => a.Id != t)).ToList();
        if (unknown.Count > 0)
        {
            throw new McpException($"Unknown tag ID(s) for forum {forum.Name}: {string.Join(", ", unknown)}. get_channel on the forum lists its tags.");
        }
    }

    /// <summary>Checks a thread auto-archive time against the four values Discord accepts.</summary>
    /// <param name="minutes">The value, or null.</param>
    /// <param name="name">The parameter name, for the error message.</param>
    /// <returns>The value, or null.</returns>
    private static int? ArchiveMinutes(int? minutes, string name)
    {
        if (minutes is { } m && Array.IndexOf([60, 1440, 4320, 10080], m) < 0)
        {
            throw new McpException($"{name} must be 60, 1440, 4320 or 10080 (minutes: 1 hour, 1 day, 3 days or 7 days).");
        }

        return minutes;
    }

    /// <summary>Reads a forum's default reaction emoji: empty clears it, otherwise a Unicode character or name:id.</summary>
    /// <param name="value">The text given.</param>
    /// <returns>The emoji to set, or one marked as clearing it.</returns>
    private static DefaultEmoji ParseDefaultEmoji(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new DefaultEmoji(true, null, null);
        }

        var parsed = EmojiParser.Parse(value, "defaultReactionEmoji");
        return parsed.Id is { } id ? new DefaultEmoji(false, id, null) : new DefaultEmoji(false, null, parsed.Name);
    }

    /// <summary>Turns a forum sort word into the sort order.</summary>
    /// <param name="value">The word.</param>
    /// <returns>The sort order.</returns>
    private static SortOrderType ParseSort(string value)
        => ToolArguments.Choice(value, "defaultSort", ("RECENT_ACTIVITY", SortOrderType.LatestActivity), ("LATEST_ACTIVITY", SortOrderType.LatestActivity), ("CREATION_TIME", SortOrderType.CreationDate), ("CREATION_DATE", SortOrderType.CreationDate));

    /// <summary>Turns a forum layout word into the layout.</summary>
    /// <param name="value">The word.</param>
    /// <returns>The layout.</returns>
    private static ForumLayoutType ParseLayout(string value)
        => ToolArguments.Choice(value, "defaultLayout", ("LIST_VIEW", ForumLayoutType.ListView), ("GALLERY_VIEW", ForumLayoutType.GalleryView));
}

/// <summary>One entry of <c>reorder_channels</c>.</summary>
public sealed record ChannelMove(
    [property: Description("Channel or category ID")] string ChannelId,
    [property: Description("New position in the channel list")] int? Position = null,
    [property: Description("Category to move the channel into")] string? ParentId = null,
    [property: Description("When moving into a category, take over its permissions")] bool? LockPermissions = null);
