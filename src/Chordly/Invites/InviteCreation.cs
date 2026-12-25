using Chordly.Channels;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Invites;

/// <summary>Creating an invite to a channel.</summary>
internal static class InviteCreation
{
    /// <summary>Creates an invite, after checking that the channel belongs to the server and can have one.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="properties">The invite.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new invite.</returns>
    public static async Task<RestInvite> CreateAsync(RestClient rest, GuildId guild, ChannelId channel, InviteProperties properties, string? reason, CancellationToken cancellationToken)
    {
        var target = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
        if (target is CategoryGuildChannel)
        {
            throw new McpException("This channel type does not support invites.");
        }

        return await rest.CreateGuildChannelInviteAsync(channel.Value, properties, ToolArguments.Reason(reason), cancellationToken);
    }
}
