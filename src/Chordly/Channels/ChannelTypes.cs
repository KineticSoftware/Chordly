using ModelContextProtocol;
using NetCord;

namespace Chordly.Channels;

/// <summary>The words the channel tools take for a kind of channel.</summary>
internal static class ChannelTypes
{
    private const string Unknown = "type must be one of: text, announcement, voice, stage, forum, media, category.";

    /// <summary>Turns a channel type word (text, voice, news, forum...) into the channel type to create.</summary>
    /// <param name="type">The word.</param>
    /// <returns>The channel type.</returns>
    public static ChannelType Parse(string type) => type.Trim().ToLowerInvariant() switch
    {
        "text" => ChannelType.TextGuildChannel,
        "announcement" or "news" => ChannelType.AnnouncementGuildChannel,
        "voice" => ChannelType.VoiceGuildChannel,
        "stage" => ChannelType.StageGuildChannel,
        "forum" => ChannelType.ForumGuildChannel,
        "media" => ChannelType.MediaForumGuildChannel,
        "category" => ChannelType.CategoryChannel,
        _ => throw new McpException(Unknown),
    };

    /// <summary>The <see cref="ChannelDescriptions.TypeName"/> label of a type given as a filter.</summary>
    /// <param name="type">The channel type word.</param>
    /// <returns>The upper-case label.</returns>
    public static string FilterLabel(string type) => type.Trim().ToLowerInvariant() switch
    {
        "text" => "TEXT",
        "announcement" or "news" => "NEWS",
        "voice" => "VOICE",
        "stage" => "STAGE",
        "forum" => "FORUM",
        "media" => "MEDIA",
        "category" => "CATEGORY",
        "thread" => "THREAD",
        _ => throw new McpException(Unknown),
    };
}
