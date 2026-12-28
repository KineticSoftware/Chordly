using System.Text.Json;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Server;

/// <summary>
/// How many channels of each type a server has. Threads are not in Discord's list, and a type that is not named here is in
/// none of the counts.
/// </summary>
/// <param name="Text">Plain text channels, application channels included.</param>
/// <param name="Announcement">Announcement channels.</param>
/// <param name="Forum">Forum channels.</param>
/// <param name="Media">Media channels.</param>
/// <param name="Voice">Voice channels.</param>
/// <param name="Stage">Stage channels.</param>
/// <param name="Categories">Categories.</param>
internal readonly record struct ChannelCounts(int Text, int Announcement, int Forum, int Media, int Voice, int Stage, int Categories)
{
    /// <summary>Counts a server's channels. The list can be over a megabyte as objects, so it is read in place.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The counts.</returns>
    public static async Task<ChannelCounts> GetAsync(RestClient rest, GuildId guild, CancellationToken cancellationToken)
    {
        using var channels = await RawRest.GetGuildListAsync(rest, $"/guilds/{guild}/channels", guild, cancellationToken);
        return Read(channels.Root);
    }

    /// <summary>Counts the channels in Discord's list.</summary>
    /// <param name="channels">The list as Discord sent it.</param>
    /// <returns>The counts.</returns>
    internal static ChannelCounts Read(JsonElement channels)
    {
        var text = 0;
        var announcement = 0;
        var forum = 0;
        var media = 0;
        var voice = 0;
        var stage = 0;
        var categories = 0;
        foreach (var channel in channels.EnumerateArray())
        {
            switch ((ChannelType)channel.GetProperty("type"u8).GetInt32())
            {
                case ChannelType.TextGuildChannel:
                case ChannelType.ApplicationGuildChannel: // NetCord makes it a kind of text channel, and list_channels shows it as one.
                    text++;
                    break;
                case ChannelType.AnnouncementGuildChannel:
                    announcement++;
                    break;
                case ChannelType.ForumGuildChannel:
                    forum++;
                    break;
                case ChannelType.MediaForumGuildChannel:
                    media++;
                    break;
                case ChannelType.VoiceGuildChannel:
                    voice++;
                    break;
                case ChannelType.StageGuildChannel:
                    stage++;
                    break;
                case ChannelType.CategoryChannel:
                    categories++;
                    break;
            }
        }

        return new(text, announcement, forum, media, voice, stage, categories);
    }
}
