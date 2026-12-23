using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Roles;

/// <summary>How roles are written for the model.</summary>
internal static class RoleText
{
    /// <summary>The text of <c>list_roles</c>: highest role first.</summary>
    /// <param name="roles">The roles to list.</param>
    /// <returns>The "Retrieved N roles" text.</returns>
    public static string List(IReadOnlyList<Role> roles)
        => ListText.Build("roles", roles.Count, ListText.Ordered(roles, static r => r.RawPosition, descending: true), AppendLine);

    /// <summary>The answer after a role was created or edited: what it is now.</summary>
    /// <param name="done">What happened to it: <c>created</c> or <c>updated</c>.</param>
    /// <param name="role">The role.</param>
    /// <returns>The text.</returns>
    public static string Saved(string done, Role role)
    {
        var sb = StringBuilders.Rent();
        sb.Append("Successfully ").Append(done).Append(" role: **").Append(role.Name).Append("** (ID: ").Append(role.Id).Append(")\nColor: ");
        AppendColor(sb, role);
        sb.Append("\nHoisted: ").Append(role.Hoist)
            .Append("\nMentionable: ").Append(role.Mentionable)
            .Append("\nPermissions: ").Append((ulong)role.Permissions);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Adds one list line for a role: name, ID, colour, position and permissions.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="role">The role.</param>
    private static void AppendLine(StringBuilder sb, Role role)
    {
        sb.Append("- ").Append(role.Name).Append(" (ID: ").Append(role.Id).Append(") | Color: ");
        AppendColor(sb, role);
        sb.Append(" | Position: ").Append(role.RawPosition).Append(" | Permissions: ").Append((ulong)role.Permissions);
    }

    /// <summary>Adds a role's colour as <c>#RRGGBB</c>, a gradient's other colours after it, or "None".</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="role">The role.</param>
    private static void AppendColor(StringBuilder sb, Role role)
    {
        var colors = role.Colors;
        if (colors.PrimaryColor.RawValue == 0)
        {
            sb.Append("None");
            return;
        }

        sb.Append(CultureInfo.InvariantCulture, $"#{colors.PrimaryColor.RawValue:X6}");
        if (colors.SecondaryColor is { } second)
        {
            sb.Append(CultureInfo.InvariantCulture, $" + #{second.RawValue:X6}");
        }

        if (colors.TertiaryColor is { } third)
        {
            sb.Append(CultureInfo.InvariantCulture, $" + #{third.RawValue:X6}");
        }
    }
}
