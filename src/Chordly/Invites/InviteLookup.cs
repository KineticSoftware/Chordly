using Chordly.Channels;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Invites;

/// <summary>Finding the invites of a server.</summary>
internal static class InviteLookup
{
    /// <summary>The active invites of the server, or of one of its channels.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">ID of the only channel wanted, or null for all.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The invites.</returns>
    public static async Task<IReadOnlyList<RestInvite>> ListAsync(RestClient rest, GuildId guild, ChannelId? channel, CancellationToken cancellationToken)
    {
        if (channel is { } only)
        {
            await ChannelDescriptions.GetInGuildAsync(rest, guild, only, cancellationToken);
            return await rest.GetGuildChannelInvitesAsync(only.Value, cancellationToken: cancellationToken);
        }

        return [.. await rest.GetGuildInvitesAsync(guild.Value, cancellationToken: cancellationToken)];
    }

    /// <summary>Reads an invite and checks that it does not belong to another server.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="code">The invite code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task RequireInServerAsync(RestClient rest, GuildId guild, string code, CancellationToken cancellationToken)
    {
        var found = await rest.GetInviteAsync(code, cancellationToken: cancellationToken);
        if (found.Guild?.Id is { } owner && owner != guild.Value)
        {
            throw new McpException($"Invite {code} does not belong to server {guild}.");
        }
    }
}
