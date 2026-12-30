using Chordly.Access;
using Chordly.Identity;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>Reading a permission overwrite's arguments, and refusing one that would lock the bot out of the channel.</summary>
internal static class OverwriteRules
{
    // Denying the bot any of these on itself would leave it unable to see the channel or undo the change.
    private const Permissions SelfLockout = Permissions.ViewChannel | Permissions.ManageChannels | Permissions.ManageRoles;

    private const string AllowPermissionsName = "allowPermissions";
    private const string DenyPermissionsName = "denyPermissions";

    /// <summary>The permissions the bot needs on a channel to undo a change there. Without Connect, Discord denies the others on a voice or stage channel too.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>Those permissions.</returns>
    private static Permissions Lockout(IGuildChannel channel) => channel is IVoiceGuildChannel ? SelfLockout | Permissions.Connect : SelfLockout;

    /// <summary>Turns a target word (role, member or user) into the overwrite type.</summary>
    /// <param name="targetType">The word given.</param>
    /// <returns>The overwrite type.</returns>
    public static PermissionOverwriteType ParseKind(string? targetType)
        => (targetType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "role" => PermissionOverwriteType.Role,
            "member" or "user" => PermissionOverwriteType.User,
            _ => throw new McpException("targetType must be 'role' or 'member'."),
        };

    /// <summary>The word for an overwrite type, used in answers.</summary>
    /// <param name="kind">The overwrite type.</param>
    /// <returns><c>role</c> or <c>member</c>.</returns>
    public static string Label(PermissionOverwriteType kind) => kind == PermissionOverwriteType.Role ? "role" : "member";

    /// <summary>Reads the allow and deny permissions from the raw and named parameters, and refuses a call that gives neither.</summary>
    /// <param name="allowRaw">Allowed permissions as a bitfield.</param>
    /// <param name="denyRaw">Denied permissions as a bitfield.</param>
    /// <param name="allowNames">Allowed permissions as names.</param>
    /// <param name="denyNames">Denied permissions as names.</param>
    /// <returns>The allowed and denied permissions.</returns>
    public static (Permissions Allow, Permissions Deny) Sets(string? allowRaw, string? denyRaw, string? allowNames, string? denyNames)
    {
        var allow = PermissionNames.Combine(allowRaw, nameof(allowRaw), allowNames, AllowPermissionsName);
        var deny = PermissionNames.Combine(denyRaw, nameof(denyRaw), denyNames, DenyPermissionsName);
        if (allow is null && deny is null)
        {
            throw new McpException("Give at least one allowed or denied permission (allowRaw, denyRaw, allowPermissions or denyPermissions).");
        }

        var overlap = (allow ?? 0) & (deny ?? 0);
        return overlap != 0
            ? throw new McpException($"The same permission cannot be both allowed and denied: {OverwriteText.Describe(overlap)}.")
            : (allow ?? 0, deny ?? 0);
    }

    /// <summary>
    /// Checks the role or member an overwrite is for exists, and refuses one whose denied permissions would leave the bot without the
    /// channel.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="bot">The bot's own account.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="channel">The channel being changed.</param>
    /// <param name="kind">Whether the target is a role or a member.</param>
    /// <param name="target">ID of the role or member.</param>
    /// <param name="deny">The permissions being denied.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when the target is checked.</returns>
    public static async Task CheckTargetAsync(
        RestClient rest, BotUser bot, GuildId guildId, IGuildChannel channel, PermissionOverwriteType kind, ulong target, Permissions deny, CancellationToken cancellationToken)
    {
        if (kind == PermissionOverwriteType.Role)
        {
            var roles = await rest.GetGuildRolesAsync(guildId.Value, cancellationToken: cancellationToken);
            if (roles.All(r => r.Id != target))
            {
                throw new McpException($"Role {target} was not found in server {guildId}.");
            }

            if ((deny & Lockout(channel)) != 0)
            {
                await RefuseRoleLockoutAsync(rest, bot, guildId, channel, new RoleId(target), deny, cancellationToken);
            }
        }
        else
        {
            if ((deny & Lockout(channel)) != 0 && (await bot.IdAsync(cancellationToken)).Value == target)
            {
                throw new McpException("Refusing to deny the bot itself View Channels, Manage Channels or Manage Roles (or Connect on a voice or stage channel): it would lose access to the channel and could not undo the change.");
            }

            await rest.GetGuildUserAsync(guildId.Value, target, cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    /// A deny on <c>@everyone</c>, or on a role the bot holds, takes the bit away from the bot just as a deny on the bot would.
    /// An allow written for the bot itself on this channel wins over a role deny, so that keeps access.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="bot">The bot's own account.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="channel">The channel being changed.</param>
    /// <param name="role">ID of the role the overwrite is for.</param>
    /// <param name="deny">The permissions being denied.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when the deny is found harmless.</returns>
    private static async Task RefuseRoleLockoutAsync(
        RestClient rest, BotUser bot, GuildId guildId, IGuildChannel channel, RoleId role, Permissions deny, CancellationToken cancellationToken)
    {
        var me = await bot.IdAsync(cancellationToken);
        if (role.Value != guildId.Value)
        {
            var member = await rest.GetGuildUserAsync(guildId.Value, me.Value, cancellationToken: cancellationToken);
            if (!member.RoleIds.Contains(role.Value))
            {
                return;
            }
        }

        var kept = channel.PermissionOverwrites.TryGetValue(me.Value, out var own) && own.Type == PermissionOverwriteType.User ? own.Allowed : 0;
        if ((deny & Lockout(channel) & ~kept) != 0)
        {
            throw new McpException(
                $"Refusing to deny {OverwriteText.Describe(deny & Lockout(channel) & ~kept)} to {(role.Value == guildId.Value ? "@everyone" : "a role the bot holds")}: the bot would lose access to the channel and could not undo it. " +
                "First allow those permissions for the bot itself with set_channel_permissions (targetType member), then repeat this call.");
        }
    }
}
