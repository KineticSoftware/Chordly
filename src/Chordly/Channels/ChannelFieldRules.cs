using System.Text.Json.Nodes;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Channels;

/// <summary>Which kind of channel each editable field belongs to.</summary>
internal static class ChannelFieldRules
{
    /// <summary>The most members a stage channel can be limited to.</summary>
    public const int MaxStageUserLimit = 10_000;

    /// <summary>The most members a voice channel can be limited to, and a stage channel when it is made (finding F-056).</summary>
    public const int MaxVoiceUserLimit = 99;

    /// <summary>Refuses a field that does not exist on this kind of channel instead of letting Discord ignore it silently.</summary>
    /// <param name="current">The channel being edited.</param>
    /// <param name="body">The edit body.</param>
    /// <param name="pinned">The pinned setting, or null.</param>
    /// <param name="tags">The tag IDs, or null.</param>
    public static void Require(IGuildChannel current, JsonObject body, bool? pinned, List<ulong>? tags)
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

        if (current is not IVoiceGuildChannel && (body.ContainsKey("bitrate") || body.ContainsKey("user_limit") || body.ContainsKey("rtc_region")))
        {
            throw new McpException($"Channel {current.Id} is a {ChannelDescriptions.TypeName(current)} channel; bitrate, userLimit and rtcRegion only apply to a voice or stage channel.");
        }

        RequireUserLimit((int?)body["user_limit"], current is StageGuildChannel ? MaxStageUserLimit : MaxVoiceUserLimit);

        if (current is not ForumGuildChannel && (body.ContainsKey("default_sort_order") || body.ContainsKey("default_forum_layout")))
        {
            throw new McpException($"Channel {current.Id} is not a forum; defaultSort and defaultLayout only apply to forums.");
        }

        if (current is not ForumGuildChannel && (body.ContainsKey("default_reaction_emoji") || body.ContainsKey("default_tag_setting")))
        {
            throw new McpException($"Channel {current.Id} is not a forum; defaultReactionEmoji and defaultTagSetting only apply to forums.");
        }

        if (current is not IVoiceGuildChannel && body.ContainsKey("video_quality_mode"))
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

    /// <summary>Refuses a user limit above what the channel can have.</summary>
    /// <param name="userLimit">The limit, or null.</param>
    /// <param name="most">The highest limit for this channel.</param>
    public static void RequireUserLimit(int? userLimit, int most)
    {
        if (userLimit > most)
        {
            throw new McpException($"userLimit must be between 0 and {most} here; only a stage channel that is there already takes up to {MaxStageUserLimit}.");
        }
    }
}
