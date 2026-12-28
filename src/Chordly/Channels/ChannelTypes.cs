using ModelContextProtocol;
using NetCord;

namespace Chordly.Channels;

/// <summary>The words the channel tools take for a kind of channel.</summary>
internal static class ChannelTypes
{
    /// <summary>The label of a type that has none of its own.</summary>
    public const string Other = "OTHER";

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

    /// <summary>
    /// The label of a type in a server's channel list, the same as <see cref="ChannelDescriptions.TypeName"/> gives for the channel as
    /// an object. Threads are not in that list.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The upper-case label.</returns>
    public static string Label(ChannelType type) => type switch
    {
        ChannelType.TextGuildChannel or ChannelType.ApplicationGuildChannel => "TEXT", // NetCord makes both text channels.
        ChannelType.AnnouncementGuildChannel => "NEWS",
        ChannelType.VoiceGuildChannel => "VOICE",
        ChannelType.StageGuildChannel => "STAGE",
        ChannelType.ForumGuildChannel => "FORUM",
        ChannelType.MediaForumGuildChannel => "MEDIA",
        ChannelType.CategoryChannel => "CATEGORY",
        _ => Other,
    };

    /// <summary>The <see cref="Label"/> of a type given as a filter.</summary>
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
