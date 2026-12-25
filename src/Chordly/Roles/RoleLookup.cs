using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Roles;

/// <summary>Finding roles, moving them, and the role none of the tools may change.</summary>
internal static class RoleLookup
{
    /// <summary>Fetches the server's roles and picks one.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="roleId">ID of the role.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The role.</returns>
    public static async Task<Role> FindAsync(RestClient rest, GuildId guild, RoleId roleId, CancellationToken cancellationToken)
    {
        var roles = await rest.GetGuildRolesAsync(guild.Value, cancellationToken: cancellationToken);
        for (var i = 0; i < roles.Count; i++)
        {
            if (roles[i].Id == roleId.Value)
            {
                return roles[i];
            }
        }

        throw new McpException($"Role {roleId} was not found in server {guild}.");
    }

    /// <summary>Sets the positions of several roles, after checking that the server has each of them.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="positions">The roles and where they go.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The server's roles as they are now.</returns>
    public static async Task<IReadOnlyList<Role>> PlaceAsync(RestClient rest, GuildId guild, RolePositionProperties[] positions, string? reason, CancellationToken cancellationToken)
    {
        var roles = await rest.GetGuildRolesAsync(guild.Value, cancellationToken: cancellationToken);
        var known = new HashSet<ulong>(roles.Count);
        for (var i = 0; i < roles.Count; i++)
        {
            known.Add(roles[i].Id);
        }

        foreach (var position in positions)
        {
            if (!known.Contains(position.Id))
            {
                throw new McpException($"Role {position.Id} was not found in server {guild}.");
            }
        }

        return await rest.ModifyGuildRolePositionsAsync(guild.Value, positions, ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>Refuses to act on the <c>@everyone</c> role, which has the same ID as the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role to act on.</param>
    /// <param name="verb">What was being attempted, for the message.</param>
    public static void RefuseEveryone(GuildId guild, RoleId role, string verb)
    {
        if (role.Value == guild.Value)
        {
            throw new McpException($"Cannot {verb} the @everyone role with this tool. That is restricted because changing it affects every member.");
        }
    }
}
