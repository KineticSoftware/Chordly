using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Images;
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

        return Describe(roles);
    }

    /// <summary>The text of <c>list_roles</c>: highest role first.</summary>
    /// <param name="roles">The roles to list.</param>
    /// <returns>The "Retrieved N roles" text, highest role first.</returns>
    internal static string Describe(IReadOnlyList<Role> roles)
        => ListText.Build("roles", roles.Count, ListText.Ordered(roles, static r => r.RawPosition, descending: true), AppendLine);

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
        var bits = RefuseAdministrator(PermissionNames.Combine(permissions, nameof(permissions), permissionNames, nameof(permissionNames)));
        var rgb = color is { } value ? RgbOf(value, nameof(color)) : (int?)null;
        var second = secondaryColor is { } s2 ? RgbOf(s2, nameof(secondaryColor)) : (int?)null;
        var third = tertiaryColor is { } s3 ? RgbOf(s3, nameof(tertiaryColor)) : (int?)null;

        var emoji = RoleEmoji(unicodeEmoji);
        var hasPicture = !string.IsNullOrWhiteSpace(icon) || !string.IsNullOrWhiteSpace(iconUrl);

        // An empty value (and no picture given) takes the picture or emoji away; NetCord cannot send a null for them, so that is a raw request.
        var clearPicture = !hasPicture && (icon is "" || iconUrl is "");
        var clearEmoji = unicodeEmoji is "";
        if (hasPicture && emoji is not null)
        {
            throw new McpException("A role has a picture (icon) or an emoji (unicodeEmoji), not both.");
        }

        var picture = hasPicture ? await LoadIconAsync(icon, iconUrl, cancellationToken) : (ImageProperties?)null;
        if (name is not null)
        {
            ToolArguments.RequireText(name, nameof(name));
        }

        if (string.IsNullOrWhiteSpace(roleId))
        {
            ToolArguments.RequireText(name, nameof(name));
            var created = await DiscordErrors.RunAsync(() => rest.CreateGuildRoleAsync(
                guild,
                new RoleProperties
                {
                    Name = name.Trim(),
                    Colors = BuildColors(rgb, second, third, current: null),
                    Hoist = hoist,
                    Icon = picture,
                    UnicodeIcon = emoji,
                    Mentionable = mentionable,
                    Permissions = bits,
                },
                ToolArguments.Reason(reason),
                cancellationToken));

            return $"Successfully created role: **{created.Name}** (ID: {created.Id.ToString(CultureInfo.InvariantCulture)})\n{Details(created)}";
        }

        var role = SnowflakeParser.Require(roleId, nameof(roleId));
        RefuseEveryone(guild, role, "edit");
        if (name is null && rgb is null && second is null && third is null && picture is null && emoji is null && !clearPicture && !clearEmoji && hoist is null && mentionable is null && bits is null)
        {
            throw new McpException("Nothing to change: give at least one of name, color, secondaryColor, tertiaryColor, icon, iconUrl, unicodeEmoji, hoist, mentionable, permissionNames or permissions.");
        }

        var updated = await DiscordErrors.RunAsync(async () =>
        {
            var current = await FindAsync(guild, role, cancellationToken);
            if (clearPicture || clearEmoji)
            {
                var removal = new JsonObject();
                if (clearPicture)
                {
                    removal["icon"] = null;
                }

                if (clearEmoji)
                {
                    removal["unicode_emoji"] = null;
                }

                await RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/roles/{role}", removal, ToolArguments.Reason(reason), cancellationToken);
                if (name is null && rgb is null && second is null && third is null && picture is null && emoji is null && hoist is null && mentionable is null && bits is null)
                {
                    return await FindAsync(guild, role, cancellationToken);
                }
            }

            return await rest.ModifyGuildRoleAsync(
                guild,
                role,
                options =>
                {
                    options.Name = name?.Trim();
                    options.Colors = BuildColors(rgb, second, third, current.Colors);
                    options.Icon = picture;
                    options.UnicodeIcon = emoji;
                    options.Hoist = hoist;
                    options.Mentionable = mentionable;
                    options.Permissions = bits;
                },
                ToolArguments.Reason(reason),
                cancellationToken);
        });

        return $"Successfully updated role: **{updated.Name}** (ID: {updated.Id.ToString(CultureInfo.InvariantCulture)})\n{Details(updated)}";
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
        RefuseEveryone(guild, role, "delete");

        var existing = await DiscordErrors.RunAsync(async () =>
        {
            var found = await FindAsync(guild, role, cancellationToken);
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
            RefuseEveryone(guild, id, "move");
            positions[i] = new RolePositionProperties(id) { Position = ToolArguments.Range(move.Position, 1, int.MaxValue, $"moves[{i}].position") };
        }

        var placed = await DiscordErrors.RunAsync(async () =>
        {
            var known = (await rest.GetGuildRolesAsync(guild, cancellationToken: cancellationToken)).Select(r => r.Id).ToHashSet();
            foreach (var p in positions)
            {
                if (!known.Contains(p.Id))
                {
                    throw new McpException($"Role {p.Id} was not found in server {guild}.");
                }
            }

            return await rest.ModifyGuildRolePositionsAsync(guild, positions, ToolArguments.Reason(reason), cancellationToken);
        });

        return Describe(placed);
    }

    /// <summary>Fetches the server's roles and picks one.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="roleId">ID of the role.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The role.</returns>
    private async Task<Role> FindAsync(ulong guild, ulong roleId, CancellationToken cancellationToken)
    {
        var roles = await rest.GetGuildRolesAsync(guild, cancellationToken: cancellationToken);
        return roles.FirstOrDefault(r => r.Id == roleId) ?? throw new McpException($"Role {roleId} was not found in server {guild}.");
    }

    /// <summary>Refuses to act on the <c>@everyone</c> role, which has the same ID as the server.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role to act on.</param>
    /// <param name="verb">What was being attempted, for the message.</param>
    private static void RefuseEveryone(ulong guild, ulong role, string verb)
    {
        // The @everyone role has the same ID as the server.
        if (role == guild)
        {
            throw new McpException($"Cannot {verb} the @everyone role with this tool. That is restricted because changing it affects every member.");
        }
    }

    /// <summary>The bot is never meant to hold Administrator, so it must not hand it out either (a hostile prompt could otherwise mint an admin role).</summary>
    /// <param name="bits">The permissions being given, or null.</param>
    /// <returns>The permissions unchanged.</returns>
    private static Permissions? RefuseAdministrator(Permissions? bits)
        => bits is { } value && value.HasFlag(Permissions.Administrator)
            ? throw new McpException("Refusing to give a role the Administrator permission. Grant the specific permissions it needs instead.")
            : bits;

    /// <summary>Checks that a colour is a 24-bit RGB number.</summary>
    /// <param name="value">The colour number.</param>
    /// <param name="name">The tool parameter name for the error message.</param>
    /// <returns>The colour.</returns>
    private static int RgbOf(int value, string name)
        => value is < 0 or > 0xFFFFFF ? throw new McpException($"{name} must be between 0 and 16777215 (0xFFFFFF).") : value;

    /// <summary>
    /// Builds the colours to send. Discord replaces the whole colours object, so a colour left out is carried over from the role being edited,
    /// and giving only a secondary or tertiary colour on an edit keeps the primary one.
    /// </summary>
    /// <param name="primary">The new main colour, or null.</param>
    /// <param name="secondary">The new second colour, or null.</param>
    /// <param name="tertiary">The new third colour, or null.</param>
    /// <param name="current">The role's colours now, or null when the role is being created.</param>
    /// <returns>The colours, or null when none were given.</returns>
    internal static RoleColorsProperties? BuildColors(int? primary, int? secondary, int? tertiary, RoleColors? current)
    {
        if (primary is null && secondary is null && tertiary is null)
        {
            return null;
        }

        var main = primary ?? current?.PrimaryColor.RawValue
            ?? throw new McpException("secondaryColor and tertiaryColor need color as well.");
        var second = secondary ?? current?.SecondaryColor?.RawValue;
        var third = tertiary ?? current?.TertiaryColor?.RawValue;
        return new RoleColorsProperties(new Color(main))
        {
            SecondaryColor = second is { } b ? new Color(b) : null,
            TertiaryColor = third is { } c ? new Color(c) : null,
        };
    }

    /// <summary>Checks a role emoji: one Unicode emoji, not a <c>:shortcode:</c> and not plain ASCII text.</summary>
    /// <param name="text">The text the tool was given, or null.</param>
    /// <returns>The trimmed emoji, or null when none was given or the text is empty (which removes the emoji).</returns>
    internal static string? RoleEmoji(string? text)
    {
        if (text is null)
        {
            return null;
        }

        if (text.Length == 0)
        {
            return null;
        }

        var emoji = text.Trim();
        if (emoji.Length is 0 or > 32 || System.Text.Ascii.IsValid(emoji))
        {
            throw new McpException("unicodeEmoji must be one Unicode emoji such as 🦊, not text or a :shortcode:.");
        }

        return emoji;
    }

    /// <summary>Loads the role picture from base64 or an https address, at most 256 KB.</summary>
    /// <param name="icon">The base64 or data-URI text, or null.</param>
    /// <param name="iconUrl">An https address, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The picture with its detected format.</returns>
    private static async Task<ImageProperties> LoadIconAsync(string? icon, string? iconUrl, CancellationToken cancellationToken)
    {
        var bytes = await RemoteImage.LoadBytesAsync(icon, iconUrl, handler: null, RemoteImage.MaxBytes, "role icons", cancellationToken, nameof(icon), nameof(iconUrl));
        try
        {
            return new ImageProperties(ImageLoader.Detect(bytes, "The role icon"), bytes);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    /// <summary>Adds one list line for a role: name, ID, colour, position and permissions.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="role">The role.</param>
    private static void AppendLine(StringBuilder sb, Role role)
    {
        sb.Append("- ").Append(role.Name).Append(" (ID: ").Append(role.Id).Append(") | Color: ");
        if (role.Colors.PrimaryColor.RawValue == 0)
        {
            sb.Append("None");
        }
        else
        {
            Span<char> hex = stackalloc char[16];
            role.Colors.PrimaryColor.RawValue.TryFormat(hex, out var written, "X6", CultureInfo.InvariantCulture);
            sb.Append('#').Append(hex[..written]);
            AppendGradient(sb, role);
        }

        sb.Append(" | Position: ").Append(role.RawPosition).Append(" | Permissions: ").Append((ulong)role.Permissions);
    }

    /// <summary>The colour, hoist, mentionable and permission lines shown after a create or edit.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The text.</returns>
    private static string Details(Role role)
        => $"Color: {ColorText(role)}\nHoisted: {role.Hoist}\nMentionable: {role.Mentionable}\nPermissions: {((ulong)role.Permissions).ToString(CultureInfo.InvariantCulture)}";

    /// <summary>A role's colour as <c>#RRGGBB</c>, or "None".</summary>
    /// <param name="role">The role.</param>
    /// <returns>The text.</returns>
    private static string ColorText(Role role)
    {
        if (role.Colors.PrimaryColor.RawValue == 0)
        {
            return "None";
        }

        var sb = new StringBuilder().Append(CultureInfo.InvariantCulture, $"#{role.Colors.PrimaryColor.RawValue:X6}");
        AppendGradient(sb, role);
        return sb.ToString();
    }

    /// <summary>Adds a gradient's other colours after the first one, as <c> + #RRGGBB</c>.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="role">The role.</param>
    private static void AppendGradient(StringBuilder sb, Role role)
    {
        if (role.Colors.SecondaryColor is { } second)
        {
            sb.Append(CultureInfo.InvariantCulture, $" + #{second.RawValue:X6}");
        }

        if (role.Colors.TertiaryColor is { } third)
        {
            sb.Append(CultureInfo.InvariantCulture, $" + #{third.RawValue:X6}");
        }
    }
}

/// <summary>One entry of <c>reorder_roles</c>.</summary>
public sealed record RoleMove(
    [property: Description("Role ID")] string RoleId,
    [property: Description("New position (1 is just above @everyone)")] int Position);
