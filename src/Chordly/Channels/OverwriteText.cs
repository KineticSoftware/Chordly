using System.Globalization;
using System.Text;
using Chordly.Access;
using NetCord;

namespace Chordly.Channels;

/// <summary>Text for permission sets and the overwrites on a channel, shared by <c>get_channel</c> and the overwrite tools.</summary>
internal static class OverwriteText
{
    /// <summary>The allow or deny set of an overwrite as labels with the raw number.</summary>
    /// <param name="permissions">The permissions to describe.</param>
    /// <returns>The text, or "none" for an empty set.</returns>
    public static string Describe(Permissions permissions)
        => permissions == 0
            ? "none"
            : string.Join(", ", PermissionCatalog.Labels(permissions)) + $" ({((ulong)permissions).ToString(CultureInfo.InvariantCulture)})";

    /// <summary>One block per overwrite, naming roles through <paramref name="roleNames"/> (which may be empty for member-only overwrites).</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="overwrites">The overwrites to describe.</param>
    /// <param name="roleNames">Role names by ID, for naming role overwrites.</param>
    public static void Append(StringBuilder sb, IEnumerable<PermissionOverwrite> overwrites, IReadOnlyDictionary<ulong, string> roleNames)
    {
        var first = true;
        foreach (var o in overwrites)
        {
            if (!first)
            {
                sb.Append('\n');
            }

            first = false;
            sb.Append("- ");
            if (o.Type == PermissionOverwriteType.Role)
            {
                sb.Append("Role ").Append(roleNames.TryGetValue(o.Id, out var name) ? name : "(unknown)");
            }
            else
            {
                sb.Append("Member");
            }

            sb.Append(" (ID: ").Append(o.Id).Append(")\n    Allow: ").Append(Describe(o.Allowed)).Append("\n    Deny: ").Append(Describe(o.Denied));
        }
    }
}
