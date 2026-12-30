using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using Chordly.Emojis;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>
/// What <c>save_channel</c> was given: set the arguments, call <see cref="Check"/>, then turn them into a new channel or the body of
/// an edit. A null argument was left out of the call.
/// </summary>
internal sealed class ChannelSettings
{
    private const int MaxSlowmodeSeconds = 21600;
    private const int MinBitrate = 8000;
    private const int MaxVoiceStatus = 500;

    private SortOrderType? _sort;
    private ForumLayoutType? _layout;
    private VideoQualityMode? _quality;
    private int? _archiveMinutes;
    private int? _threadArchiveMinutes;
    private DefaultEmoji? _reactionEmoji;
    private string? _tagSetting;

    /// <summary>The channel's name.</summary>
    public string? Name { get; init; }

    /// <summary>The kind of channel to create.</summary>
    public string? Type { get; init; }

    /// <summary>The topic; empty clears it.</summary>
    public string? Topic { get; init; }

    /// <summary>Whether the channel is age-restricted.</summary>
    public bool? Nsfw { get; init; }

    /// <summary>Slowmode in seconds.</summary>
    public int? Slowmode { get; init; }

    /// <summary>The category; empty takes the channel out of its category.</summary>
    public string? CategoryId { get; init; }

    /// <summary>The position in the channel list.</summary>
    public int? Position { get; init; }

    /// <summary>Voice bitrate.</summary>
    public int? Bitrate { get; init; }

    /// <summary>Voice user limit.</summary>
    public int? UserLimit { get; init; }

    /// <summary>Voice region; empty selects automatic.</summary>
    public string? RtcRegion { get; init; }

    /// <summary>A forum's default sort word.</summary>
    public string? DefaultSort { get; init; }

    /// <summary>A forum's default layout word.</summary>
    public string? DefaultLayout { get; init; }

    /// <summary>Whether a thread is archived.</summary>
    public bool? Archived { get; init; }

    /// <summary>Whether a thread is locked.</summary>
    public bool? Locked { get; init; }

    /// <summary>Whether a forum post is pinned.</summary>
    public bool? Pinned { get; init; }

    /// <summary>A forum post's tags, comma-separated; empty clears them.</summary>
    public string? TagIds { get; init; }

    /// <summary>A voice channel's status line; empty clears it.</summary>
    public string? VoiceStatus { get; init; }

    /// <summary>The video quality word.</summary>
    public string? VideoQualityMode { get; init; }

    /// <summary>Minutes after which new threads archive themselves.</summary>
    public int? DefaultAutoArchiveDuration { get; init; }

    /// <summary>A forum's default reaction emoji; empty clears it.</summary>
    public string? DefaultReactionEmoji { get; init; }

    /// <summary>The slowmode new threads start with.</summary>
    public int? DefaultThreadSlowmode { get; init; }

    /// <summary>A forum's tag filter word; empty puts back Discord's default.</summary>
    public string? DefaultTagSetting { get; init; }

    /// <summary>Whether a forum post must have a tag.</summary>
    public bool? RequireTag { get; init; }

    /// <summary>A forum's tags to add, change or delete.</summary>
    public List<ForumTagInput>? AvailableTags { get; init; }

    /// <summary>Whether members can add others to a private thread.</summary>
    public bool? Invitable { get; init; }

    /// <summary>Minutes after which this thread archives itself.</summary>
    public int? AutoArchiveDuration { get; init; }

    /// <summary>The tag IDs read from <see cref="TagIds"/>, or null when it was left out.</summary>
    public List<ulong>? Tags { get; private set; }

    /// <summary>Checks the values that can be checked before anything is looked up, and reads the words among them.</summary>
    /// <returns>These settings.</returns>
    public ChannelSettings Check()
    {
        if (VoiceStatus is { Length: > MaxVoiceStatus })
        {
            throw new McpException($"voiceStatus can be at most {MaxVoiceStatus} characters.");
        }

        ToolArguments.OptionalRange(Slowmode, 0, MaxSlowmodeSeconds, "slowmode");
        ToolArguments.OptionalRange(Position, 0, int.MaxValue, "position");
        ToolArguments.OptionalRange(UserLimit, 0, ChannelFieldRules.MaxStageUserLimit, "userLimit");
        if (Bitrate is { } bitrate && bitrate < MinBitrate)
        {
            throw new McpException($"bitrate must be at least {MinBitrate} bits/s.");
        }

        _sort = DefaultSort is null ? null : ParseSort(DefaultSort);
        _layout = DefaultLayout is null ? null : ParseLayout(DefaultLayout);
        Tags = TagIds is null ? null : ForumTagInput.ParseIds(TagIds);
        _quality = VideoQualityMode is null
            ? null
            : ToolArguments.Choice(VideoQualityMode, "videoQualityMode", ("auto", NetCord.VideoQualityMode.Auto), ("full", NetCord.VideoQualityMode.Full), ("720p", NetCord.VideoQualityMode.Full));
        _archiveMinutes = ArchiveMinutes(DefaultAutoArchiveDuration, "defaultAutoArchiveDuration");
        _threadArchiveMinutes = ArchiveMinutes(AutoArchiveDuration, "autoArchiveDuration");
        ToolArguments.OptionalRange(DefaultThreadSlowmode, 0, MaxSlowmodeSeconds, "defaultThreadSlowmode");
        _reactionEmoji = DefaultReactionEmoji is null ? null : ParseDefaultEmoji(DefaultReactionEmoji);
        _tagSetting = DefaultTagSetting is null ? null : (string.IsNullOrWhiteSpace(DefaultTagSetting)
            ? string.Empty
            : ToolArguments.Choice(DefaultTagSetting, "defaultTagSetting", ("all", "match_all"), ("match_all", "match_all"), ("any", "match_some"), ("some", "match_some"), ("match_some", "match_some")));
        ForumTagInput.Check(AvailableTags);
        return this;
    }

    /// <summary>The channel to create, refusing the settings that only an existing channel or thread has.</summary>
    /// <returns>The channel's properties.</returns>
    public GuildChannelProperties ToNewChannel()
    {
        if (Archived is not null || Locked is not null || Pinned is not null || Tags is not null || Invitable is not null || AutoArchiveDuration is not null)
        {
            throw new McpException("archived, locked, pinned, tagIds, invitable and autoArchiveDuration apply to an existing thread or forum post; to start one use create_thread.");
        }

        if (RequireTag is not null || _tagSetting is not null)
        {
            throw new McpException("requireTag and defaultTagSetting apply to an existing forum; create the forum first, then set them.");
        }

        if (VoiceStatus is not null)
        {
            throw new McpException("voiceStatus applies to an existing voice channel; create the channel first, then set it.");
        }

        var name = ToolArguments.RequireText(Name, "name");
        if (string.IsNullOrWhiteSpace(Type))
        {
            throw new McpException("type is required when creating a channel: text, announcement, voice, stage, forum, media or category.");
        }

        var kind = ChannelTypes.Parse(Type);
        ChannelFieldRules.RequireUserLimit(UserLimit, ChannelFieldRules.MaxVoiceUserLimit);
        var parent = ChannelId.Optional(CategoryId, "categoryId");
        if (kind == ChannelType.CategoryChannel && parent is not null)
        {
            throw new McpException("A category cannot be put inside another category.");
        }

        return new GuildChannelProperties(name.Trim(), kind)
        {
            ParentId = parent?.Value,
            Topic = Topic,
            Nsfw = Nsfw,
            Slowmode = Slowmode,
            Position = Position,
            Bitrate = Bitrate,
            UserLimit = UserLimit,
            RtcRegion = string.IsNullOrWhiteSpace(RtcRegion) ? null : RtcRegion.Trim(),
            DefaultSortOrder = _sort,
            DefaultForumLayout = _layout,
            VideoQualityMode = _quality,
            DefaultAutoArchiveDuration = _archiveMinutes is { } minutes ? (ThreadArchiveDuration)minutes : null,
            DefaultThreadSlowmode = DefaultThreadSlowmode,
            DefaultReactionEmoji = _reactionEmoji switch
            {
                { Clear: false, Id: { } emojiId } => EmojiProperties.Custom(emojiId.Value),
                { Clear: false, Name: { } character } => EmojiProperties.Standard(character),
                _ => null,
            },
            AvailableTags = AvailableTags is null ? null : ForumTagInput.ForCreate(AvailableTags),
        };
    }

    /// <summary>
    /// The body of an edit, built from the settings that need no look-up. Refuses a new type, and a call that changes nothing.
    /// </summary>
    /// <returns>The body, and the category to move into, which the caller checks exists.</returns>
    public (JsonObject Body, ChannelId? Category) ToPatch()
    {
        JsonObject body = ChannelOps.Patch(Name, Topic, Nsfw, Slowmode, Position);
        body.Set("bitrate", Bitrate);
        body.Set("user_limit", UserLimit);

        if (RtcRegion is not null)
        {
            body["rtc_region"] = string.IsNullOrWhiteSpace(RtcRegion) ? null : RtcRegion.Trim();
        }

        body.Set("default_sort_order", (int?)_sort);
        body.Set("default_forum_layout", (int?)_layout);
        body.Set("archived", Archived);
        body.Set("locked", Locked);
        body.Set("video_quality_mode", (int?)_quality);
        body.Set("default_auto_archive_duration", _archiveMinutes);

        if (_reactionEmoji is { } reaction)
        {
            body["default_reaction_emoji"] = reaction.Clear
                ? null
                : new JsonObject
                {
                    ["emoji_id"] = reaction.Id?.ToString(CultureInfo.InvariantCulture),
                    ["emoji_name"] = reaction.Name,
                };
        }

        body.Set("default_thread_rate_limit_per_user", DefaultThreadSlowmode);

        if (_tagSetting is not null)
        {
            body["default_tag_setting"] = _tagSetting.Length == 0 ? null : _tagSetting;
        }

        body.Set("invitable", Invitable);
        body.Set("auto_archive_duration", _threadArchiveMinutes);

        var category = ChannelOps.ApplyCategory(body, CategoryId, "categoryId");
        if (body.Count == 0 && Pinned is null && Tags is null && VoiceStatus is null && RequireTag is null && AvailableTags is null)
        {
            throw new McpException("Nothing to change: give at least one field to update.");
        }

        return (body, category);
    }

    /// <summary>Refuses a type on an existing channel: Discord cannot change it.</summary>
    public void RequireNoType()
    {
        if (Type is not null)
        {
            throw new McpException("type cannot be changed on an existing channel. Leave it out to edit.");
        }
    }

    /// <summary>Adds the settings that build on a forum's current state: whether a post needs a tag, and its tags.</summary>
    /// <param name="body">The edit body being built.</param>
    /// <param name="current">The channel as it is now.</param>
    public void ApplyForumSettings(JsonObject body, IGuildChannel current)
    {
        if (RequireTag is null && AvailableTags is null)
        {
            return;
        }

        if (current is not ForumGuildChannel forum)
        {
            throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; requireTag and availableTags only apply to a forum.");
        }

        if (RequireTag is { } mustTag)
        {
            body["flags"] = (int)(mustTag ? forum.Flags | ChannelFlags.RequireTag : forum.Flags & ~ChannelFlags.RequireTag);
        }

        if (AvailableTags is not null)
        {
            body["available_tags"] = ForumTagInput.Merge(forum, AvailableTags);
        }
    }

    /// <summary>Checks a thread auto-archive time against the four values Discord accepts.</summary>
    /// <param name="minutes">The value, or null.</param>
    /// <param name="name">The parameter name, for the error message.</param>
    /// <returns>The value, or null.</returns>
    private static int? ArchiveMinutes(int? minutes, string name)
        => minutes is null or 60 or 1440 or 4320 or 10080
            ? minutes
            : throw new McpException($"{name} must be 60, 1440, 4320 or 10080 (minutes: 1 hour, 1 day, 3 days or 7 days).");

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
        return parsed.Id is { } id ? new DefaultEmoji(false, new EmojiId(id), null) : new DefaultEmoji(false, null, parsed.Name);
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

/// <summary>A default reaction emoji: set to a Unicode character or a custom emoji, or cleared.</summary>
/// <param name="Clear">True when the emoji is to be removed.</param>
/// <param name="Id">The custom emoji ID, if it is one.</param>
/// <param name="Name">The Unicode character, if it is one.</param>
internal readonly record struct DefaultEmoji(bool Clear, EmojiId? Id, string? Name);
