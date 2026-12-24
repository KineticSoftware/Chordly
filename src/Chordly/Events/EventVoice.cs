using Chordly.Channels;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Events;

/// <summary>The channel of a voice or stage event.</summary>
internal static class EventVoice
{
    /// <summary>Checks that the channel is a voice or stage channel of the server.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task RequireAsync(RestClient rest, GuildId guild, ChannelId channel, CancellationToken cancellationToken)
    {
        var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
        if (found is not IVoiceGuildChannel)
        {
            throw new McpException($"Channel {channel} is not a voice or stage channel.");
        }
    }
}
