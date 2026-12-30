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

    /// <summary>
    /// Checks that an invite does not belong to another server. Discord refuses to show an invite that is for some people only to a
    /// bot that neither made it nor is one of them (finding F-062), so such an invite is looked for among the server's own.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="code">The invite code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task RequireInServerAsync(RestClient rest, GuildId guild, string code, CancellationToken cancellationToken)
    {
        try
        {
            var found = await rest.GetInviteAsync(code, cancellationToken: cancellationToken);
            if (found.Guild?.Id is not { } owner || owner == guild.Value)
            {
                return;
            }
        }
        catch (RestException ex) when (ex.Error?.Code == 50013)
        {
            if (await IsAmongAsync(rest, guild, code, cancellationToken))
            {
                return;
            }
        }

        throw new McpException($"Invite {code} does not belong to server {guild}.");
    }

    /// <summary>Whether a code is one of the server's active invites.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="code">The invite code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when it is.</returns>
    private static async Task<bool> IsAmongAsync(RestClient rest, GuildId guild, string code, CancellationToken cancellationToken)
    {
        foreach (var invite in await rest.GetGuildInvitesAsync(guild.Value, cancellationToken: cancellationToken))
        {
            if (invite.Code == code)
            {
                return true;
            }
        }

        return false;
    }
}
