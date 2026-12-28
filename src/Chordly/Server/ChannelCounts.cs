using System.Text.Json;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Server;

/// <summary>
/// How many channels of the main types a server has. Announcement, stage, forum and media channels are in none of the three.
/// </summary>
/// <param name="Text">Plain text channels, application channels included.</param>
/// <param name="Voice">Voice channels.</param>
/// <param name="Categories">Categories.</param>
internal readonly record struct ChannelCounts(int Text, int Voice, int Categories)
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
        var voice = 0;
        var categories = 0;
        foreach (var channel in channels.EnumerateArray())
        {
            switch ((ChannelType)channel.GetProperty("type"u8).GetInt32())
            {
                case ChannelType.TextGuildChannel:
                case ChannelType.ApplicationGuildChannel: // NetCord makes it a kind of text channel, and list_channels shows it as one.
                    text++;
                    break;
                case ChannelType.VoiceGuildChannel:
                    voice++;
                    break;
                case ChannelType.CategoryChannel:
                    categories++;
                    break;
            }
        }

        return new(text, voice, categories);
    }
}
