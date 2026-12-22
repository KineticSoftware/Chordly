using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Identity;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Channels;

[McpServerToolType]
[ToolGroup("Channels")]
public sealed class OverwriteTools(RestClient rest, GuildResolver guilds, BotUser bot)
{
    private const string OnlyOwn = "The bot can only allow or deny permissions it holds itself";

    // Denying the bot any of these on itself would leave it unable to see the channel or undo the change.
    private const Permissions SelfLockout = Permissions.ViewChannel | Permissions.ManageChannels | Permissions.ManageRoles;

    /// <summary>
    /// Create or replace the permission overwrite of a role or a member on a channel or category. Give the allowed and denied permissions
    /// as names such as VIEW_CHANNEL,SEND_MESSAGES and/or as raw bitfield strings. The bot refuses to deny itself (or @everyone, or a
    /// role it holds) View Channels, Manage Channels or Manage Roles, because it could not undo that. The current overwrites are listed
    /// by get_channel
    /// </summary>
    /// <param name="channelId">Channel or category ID</param>
    /// <param name="targetType">Whether targetId is a 'role' or a 'member'</param>
    /// <param name="targetId">Role ID (the @everyone role has the server's ID) or user ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="allowPermissions">Allowed permissions as comma-separated names (e.g. VIEW_CHANNEL,SEND_MESSAGES)</param>
    /// <param name="denyPermissions">Denied permissions as comma-separated names (e.g. SEND_MESSAGES,MANAGE_MESSAGES)</param>
    /// <param name="allowRaw">Allowed permissions as a raw bitfield (digits)</param>
    /// <param name="denyRaw">Denied permissions as a raw bitfield (digits)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "set_channel_permissions", Title = "Set channel permissions", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ManageRoles, When = OnlyOwn)]
    [Description("Create or replace the permission overwrite of a role or a member on a channel or category. Give the allowed and denied permissions as names such as VIEW_CHANNEL,SEND_MESSAGES and/or as raw bitfield strings. " +
        "The bot refuses to deny itself (or @everyone, or a role it holds) View Channels, Manage Channels or Manage Roles, because it could not undo that. The current overwrites are listed by get_channel")]
    public async Task<string> SetChannelPermissions(
        [Description("Channel or category ID")] string channelId,
        [Description("Whether targetId is a 'role' or a 'member'")] string targetType,
        [Description("Role ID (the @everyone role has the server's ID) or user ID")] string targetId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Allowed permissions as comma-separated names (e.g. VIEW_CHANNEL,SEND_MESSAGES)")] string? allowPermissions = null,
        [Description("Denied permissions as comma-separated names (e.g. SEND_MESSAGES,MANAGE_MESSAGES)")] string? denyPermissions = null,
        [Description("Allowed permissions as a raw bitfield (digits)")] string? allowRaw = null,
        [Description("Denied permissions as a raw bitfield (digits)")] string? denyRaw = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        var target = SnowflakeParser.Require(targetId, nameof(targetId));
        var kind = ParseKind(targetType);
        var (allow, deny) = Sets(allowRaw, denyRaw, allowPermissions, denyPermissions);

        await DiscordErrors.RunAsync(async () =>
        {
            var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            if (kind == PermissionOverwriteType.Role)
            {
                var roles = await rest.GetGuildRolesAsync(guild, cancellationToken: cancellationToken);
                if (roles.All(r => r.Id != target))
                {
                    throw new McpException($"Role {target} was not found in server {guild}.");
                }

                if ((deny & SelfLockout) != 0)
                {
                    await RefuseRoleLockoutAsync(guild, found, target, deny, cancellationToken);
                }
            }
            else
            {
                if ((deny & SelfLockout) != 0 && await bot.IdAsync(cancellationToken) == target)
                {
                    throw new McpException("Refusing to deny the bot itself View Channels, Manage Channels or Manage Roles: it would lose access to the channel and could not undo the change.");
                }

                await rest.GetGuildUserAsync(guild, target, cancellationToken: cancellationToken);
            }

            await rest.ModifyGuildChannelPermissionsAsync(
                channel,
                new PermissionOverwriteProperties(target, kind) { Allowed = allow, Denied = deny },
                ToolArguments.Reason(reason),
                cancellationToken);
        });

        return $"Set the overwrite of {Label(kind)} {targetId.Trim()} on channel {channelId.Trim()}. Allow: {OverwriteText.Describe(allow)}. Deny: {OverwriteText.Describe(deny)}.";
    }

    /// <summary>
    /// Remove the permission overwrite of a role or a member from a channel or category, so the channel falls back to the role's own
    /// permissions
    /// </summary>
    /// <param name="channelId">Channel or category ID</param>
    /// <param name="targetType">Whether targetId is a 'role' or a 'member'</param>
    /// <param name="targetId">Target role or user ID</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "remove_channel_permissions", Title = "Remove channel permissions", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ManageRoles)]
    [Description("Remove the permission overwrite of a role or a member from a channel or category, so the channel falls back to the role's own permissions")]
    public async Task<string> RemoveChannelPermissions(
        [Description("Channel or category ID")] string channelId,
        [Description("Whether targetId is a 'role' or a 'member'")] string targetType,
        [Description("Target role or user ID")] string targetId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        var target = SnowflakeParser.Require(targetId, nameof(targetId));
        var kind = ParseKind(targetType);

        await DiscordErrors.RunAsync(async () =>
        {
            var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            if (!found.PermissionOverwrites.TryGetValue(target, out var existing) || existing.Type != kind)
            {
                throw new McpException($"Channel {channel} has no {Label(kind)} overwrite for {target}.");
            }

            await rest.DeleteGuildChannelPermissionAsync(channel, target, ToolArguments.Reason(reason), cancellationToken);
        });

        return $"Deleted the {Label(kind)} overwrite of {targetId.Trim()} from channel {channelId.Trim()}";
    }

    /// <summary>Turns a target word (role, member or user) into the overwrite type.</summary>
    /// <param name="targetType">The word given.</param>
    /// <returns>The overwrite type.</returns>
    private static PermissionOverwriteType ParseKind(string? targetType)
        => (targetType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "role" => PermissionOverwriteType.Role,
            "member" or "user" => PermissionOverwriteType.User,
            _ => throw new McpException("targetType must be 'role' or 'member'."),
        };

    /// <summary>The word for an overwrite type, used in answers.</summary>
    /// <param name="kind">The overwrite type.</param>
    /// <returns><c>role</c> or <c>member</c>.</returns>
    private static string Label(PermissionOverwriteType kind) => kind == PermissionOverwriteType.Role ? "role" : "member";

    /// <summary>
    /// A deny on <c>@everyone</c>, or on a role the bot holds, takes the bit away from the bot just as a deny on the bot would.
    /// An allow written for the bot itself on this channel wins over a role deny, so that keeps access.
    /// </summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">The channel being changed.</param>
    /// <param name="role">ID of the role the overwrite is for.</param>
    /// <param name="deny">The permissions being denied.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private async Task RefuseRoleLockoutAsync(ulong guild, IGuildChannel channel, ulong role, Permissions deny, CancellationToken cancellationToken)
    {
        var me = await bot.IdAsync(cancellationToken);
        if (role != guild)
        {
            var member = await rest.GetGuildUserAsync(guild, me, cancellationToken: cancellationToken);
            if (!member.RoleIds.Contains(role))
            {
                return;
            }
        }

        var kept = channel.PermissionOverwrites.TryGetValue(me, out var own) && own.Type == PermissionOverwriteType.User ? own.Allowed : 0;
        if ((deny & SelfLockout & ~kept) != 0)
        {
            throw new McpException(
                $"Refusing to deny {OverwriteText.Describe(deny & SelfLockout & ~kept)} to {(role == guild ? "@everyone" : "a role the bot holds")}: the bot would lose access to the channel and could not undo it. " +
                "First allow those permissions for the bot itself with set_channel_permissions (targetType member), then repeat this call.");
        }
    }

    /// <summary>Reads the allow and deny permissions from the raw and named parameters, and refuses a call that gives neither.</summary>
    /// <param name="allowRaw">Allowed permissions as a bitfield.</param>
    /// <param name="denyRaw">Denied permissions as a bitfield.</param>
    /// <param name="allowNames">Allowed permissions as names.</param>
    /// <param name="denyNames">Denied permissions as names.</param>
    /// <returns>The allowed and denied permissions.</returns>
    private static (Permissions Allow, Permissions Deny) Sets(string? allowRaw, string? denyRaw, string? allowNames, string? denyNames)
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

    private const string AllowPermissionsName = "allowPermissions";
    private const string DenyPermissionsName = "denyPermissions";
}
