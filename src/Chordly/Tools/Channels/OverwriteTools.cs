using System.ComponentModel;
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

    /// <summary>
    /// Create or replace the permission overwrite of a role or a member on a channel or category. Give the allowed and denied permissions
    /// as names such as VIEW_CHANNEL,SEND_MESSAGES and/or as raw bitfield strings. The bot refuses to deny itself (or @everyone, or a
    /// role it holds) View Channels, Manage Channels or Manage Roles, or Connect on a voice or stage channel, because it could not undo
    /// that. The current overwrites are listed by get_channel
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
        "The bot refuses to deny itself (or @everyone, or a role it holds) View Channels, Manage Channels or Manage Roles, or Connect on a voice or stage channel, because it could not undo that. The current overwrites are listed by get_channel")]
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
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var target = SnowflakeParser.Require(targetId, nameof(targetId));
        var kind = OverwriteRules.ParseKind(targetType);
        var (allow, deny) = OverwriteRules.Sets(allowRaw, denyRaw, allowPermissions, denyPermissions);

        await DiscordErrors.RunAsync(async () =>
        {
            var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            await OverwriteRules.CheckTargetAsync(rest, bot, guild, found, kind, target, deny, cancellationToken);

            await rest.ModifyGuildChannelPermissionsAsync(
                channel.Value,
                new PermissionOverwriteProperties(target, kind) { Allowed = allow, Denied = deny },
                ToolArguments.Reason(reason),
                cancellationToken);
        });

        return $"Set the overwrite of {OverwriteRules.Label(kind)} {targetId.Trim()} on channel {channelId.Trim()}. Allow: {OverwriteText.Describe(allow)}. Deny: {OverwriteText.Describe(deny)}.";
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
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var target = SnowflakeParser.Require(targetId, nameof(targetId));
        var kind = OverwriteRules.ParseKind(targetType);

        await DiscordErrors.RunAsync(async () =>
        {
            var found = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            if (!found.PermissionOverwrites.TryGetValue(target, out var existing) || existing.Type != kind)
            {
                throw new McpException($"Channel {channel} has no {OverwriteRules.Label(kind)} overwrite for {target}.");
            }

            await rest.DeleteGuildChannelPermissionAsync(channel.Value, target, ToolArguments.Reason(reason), cancellationToken);
        });

        return $"Deleted the {OverwriteRules.Label(kind)} overwrite of {targetId.Trim()} from channel {channelId.Trim()}";
    }
}
