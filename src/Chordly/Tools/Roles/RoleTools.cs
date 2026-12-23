using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Roles;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Roles;

[McpServerToolType]
[ToolGroup("Roles")]
public sealed class RoleTools(RestClient rest, GuildResolver guilds)
{
    private const string Hierarchy = "The bot's top role must be above the role it manages";

    /// <summary>
    /// Lists the server's roles with ID, name, color, position and permissions
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "list_roles", Title = "List roles", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions]
    [Description("Lists the server's roles with ID, name, color, position and permissions")]
    public async Task<string> ListRoles(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var roles = await DiscordErrors.RunAsync(() => rest.GetGuildRolesAsync(guild, cancellationToken: cancellationToken));
        if (roles.Count == 0)
        {
            return "No roles found on this server.";
        }

        return RoleText.List(roles);
    }

    /// <summary>
    /// Create a role (leave roleId out and give name) or edit one (give roleId and only the fields to change). Give permissions as names
    /// such as SEND_MESSAGES,VIEW_CHANNEL (permissionNames) and/or as a raw bitfield (permissions). The bot can only give a role
    /// permissions it holds itself and never the Administrator permission. The @everyone role cannot be edited with this tool. Not
    /// idempotent when it creates. Roles are given to members with edit_member and ordered with reorder_roles
    /// </summary>
    /// <param name="roleId">ID of the role to edit. Leave out to create a role</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="name">Name of the role (required when creating)</param>
    /// <param name="color">Color value as integer (e.g., 16711680 for red)</param>
    /// <param name="secondaryColor">Second color of a gradient, as an integer. Needs color; the server needs the enhanced role colors perk</param>
    /// <param name="tertiaryColor">Third color of a holographic style, as an integer. Needs color and secondaryColor; the server needs the enhanced role colors perk</param>
    /// <param name="icon">Role picture as base64 or a data URI (PNG, JPEG or GIF, up to 256 KB). The server needs the role icons perk. A role has a picture or an emoji, not both. An empty value removes the picture</param>
    /// <param name="iconUrl">Role picture as an https address, used instead of icon</param>
    /// <param name="unicodeEmoji">One Unicode emoji to show beside the role, e.g. 🦊 (the server needs the role icons perk). An empty value removes the emoji</param>
    /// <param name="hoist">Whether the role is displayed separately in the member list</param>
    /// <param name="mentionable">Whether anyone can mention the role</param>
    /// <param name="permissionNames">Permissions as comma-separated names (e.g. SEND_MESSAGES,VIEW_CHANNEL)</param>
    /// <param name="permissions">Permissions bitfield as a string of digits</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_role", Title = "Create or edit role", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageRoles, When = Hierarchy)]
    [Description("Create a role (leave roleId out and give name) or edit one (give roleId and only the fields to change). Give permissions as names such as SEND_MESSAGES,VIEW_CHANNEL (permissionNames) and/or as a raw bitfield (permissions). " +
        "The bot can only give a role permissions it holds itself and never the Administrator permission. The @everyone role cannot be edited with this tool. Not idempotent when it creates. Roles are given to members with edit_member and ordered with reorder_roles")]
    public async Task<string> SaveRole(
        [Description("ID of the role to edit. Leave out to create a role")] string? roleId = null,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Name of the role (required when creating)")] string? name = null,
        [Description("Color value as integer (e.g., 16711680 for red)")] int? color = null,
        [Description("Second color of a gradient, as an integer. Needs color; the server needs the enhanced role colors perk")] int? secondaryColor = null,
        [Description("Third color of a holographic style, as an integer. Needs color and secondaryColor; the server needs the enhanced role colors perk")] int? tertiaryColor = null,
        [Description("Role picture as base64 or a data URI (PNG, JPEG or GIF, up to 256 KB). The server needs the role icons perk. A role has a picture or an emoji, not both. An empty value removes the picture")] string? icon = null,
        [Description("Role picture as an https address, used instead of icon")] string? iconUrl = null,
        [Description("One Unicode emoji to show beside the role, e.g. 🦊 (the server needs the role icons perk). An empty value removes the emoji")] string? unicodeEmoji = null,
        [Description("Whether the role is displayed separately in the member list")] bool? hoist = null,
        [Description("Whether anyone can mention the role")] bool? mentionable = null,
        [Description("Permissions as comma-separated names (e.g. SEND_MESSAGES,VIEW_CHANNEL)")] string? permissionNames = null,
        [Description("Permissions bitfield as a string of digits")] string? permissions = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var settings = await RoleSettings.ReadAsync(name, color, secondaryColor, tertiaryColor, icon, iconUrl, unicodeEmoji, hoist, mentionable, permissionNames, permissions, cancellationToken);
        if (string.IsNullOrWhiteSpace(roleId))
        {
            ToolArguments.RequireText(name, nameof(name));
            var created = await DiscordErrors.RunAsync(() => settings.CreateAsync(rest, guild, reason, cancellationToken));
            return RoleText.Saved("created", created);
        }

        var role = SnowflakeParser.Require(roleId, nameof(roleId));
        RoleLookup.RefuseEveryone(guild, role, "edit");
        if (settings.ChangesNothing)
        {
            throw new McpException("Nothing to change: give at least one of name, color, secondaryColor, tertiaryColor, icon, iconUrl, unicodeEmoji, hoist, mentionable, permissionNames or permissions.");
        }

        var updated = await DiscordErrors.RunAsync(() => settings.ModifyAsync(rest, guild, role, reason, cancellationToken));
        return RoleText.Saved("updated", updated);
    }

    /// <summary>
    /// Deletes a role from the server for good. The @everyone role cannot be deleted
    /// </summary>
    /// <param name="roleId">ID of the role to delete</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_role", Title = "Delete role", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageRoles, When = Hierarchy)]
    [Description("Deletes a role from the server for good. The @everyone role cannot be deleted")]
    public async Task<string> DeleteRole(
        [Description("ID of the role to delete")] string roleId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var role = SnowflakeParser.Require(roleId, nameof(roleId));
        RoleLookup.RefuseEveryone(guild, role, "delete");

        var existing = await DiscordErrors.RunAsync(async () =>
        {
            var found = await RoleLookup.FindAsync(rest, guild, role, cancellationToken);
            await rest.DeleteGuildRoleAsync(guild, role, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return $"Successfully deleted role: **{existing.Name}** (ID: {roleId.Trim()})";
    }

    /// <summary>
    /// Set the position of several roles in one call (up to 100). Higher positions rank higher; the bot can only place roles below its
    /// own top role. The @everyone role cannot be moved. list_roles shows the current positions
    /// </summary>
    /// <param name="moves">The roles to place</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "reorder_roles", Title = "Reorder roles", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageRoles, When = Hierarchy)]
    [Description("Set the position of several roles in one call (up to 100). Higher positions rank higher; the bot can only place roles below its own top role. The @everyone role cannot be moved. list_roles shows the current positions")]
    public async Task<string> ReorderRoles(
        [Description("The roles to place")] RoleMove[] moves,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        if (moves is not { Length: > 0 and <= 100 })
        {
            throw new McpException("moves must list 1 to 100 roles.");
        }

        var positions = new RolePositionProperties[moves.Length];
        for (var i = 0; i < moves.Length; i++)
        {
            var move = moves[i] ?? throw new McpException($"moves[{i}] is empty.");
            var id = SnowflakeParser.Require(move.RoleId, $"moves[{i}].roleId");
            RoleLookup.RefuseEveryone(guild, id, "move");
            positions[i] = new RolePositionProperties(id) { Position = ToolArguments.Range(move.Position, 1, int.MaxValue, $"moves[{i}].position") };
        }

        var placed = await DiscordErrors.RunAsync(() => RoleLookup.PlaceAsync(rest, guild, positions, reason, cancellationToken));
        return RoleText.List(placed);
    }
}

/// <summary>One entry of <c>reorder_roles</c>.</summary>
public sealed record RoleMove(
    [property: Description("Role ID")] string RoleId,
    [property: Description("New position (1 is just above @everyone)")] int Position);
