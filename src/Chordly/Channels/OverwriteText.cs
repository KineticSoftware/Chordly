using System.Text;
using System.Text.Json;
using Chordly.Access;
using Chordly.Common;
using NetCord;

namespace Chordly.Channels;

/// <summary>Text for permission sets and the overwrites on a channel, shared by <c>get_channel</c> and the overwrite tools.</summary>
internal static class OverwriteText
{
    /// <summary>The allow or deny set of an overwrite as labels with the raw number.</summary>
    /// <param name="permissions">The permissions to describe.</param>
    /// <returns>The text, or "none" for an empty set.</returns>
    public static string Describe(Permissions permissions)
    {
        var sb = StringBuilders.Rent();
        AppendSet(sb, permissions);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>One block per overwrite, naming roles through <paramref name="roles"/> (which may be empty for member-only overwrites).</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="overwrites">The overwrites to describe.</param>
    /// <param name="roles">Discord's list of the server's roles, for naming role overwrites.</param>
    public static void Append(StringBuilder sb, IEnumerable<PermissionOverwrite> overwrites, JsonElement roles)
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
                sb.Append("Role ");
                AppendName(sb, o.Id, roles);
            }
            else
            {
                sb.Append("Member");
            }

            sb.Append(" (ID: ").Append(o.Id).Append(")\n    Allow: ");
            AppendSet(sb, o.Allowed);
            sb.Append("\n    Deny: ");
            AppendSet(sb, o.Denied);
        }
    }

    /// <summary>Adds what <see cref="Describe"/> returns.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="permissions">The permissions to describe.</param>
    private static void AppendSet(StringBuilder sb, Permissions permissions)
    {
        if (permissions == 0)
        {
            sb.Append("none");
            return;
        }

        PermissionCatalog.AppendLabels(sb, permissions);
        sb.Append(" (").Append((ulong)permissions).Append(')');
    }

    /// <summary>Adds the name of a role. A plain search: a table of every role costs more than it saves for the few overwrites a channel has.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="id">ID of the role.</param>
    /// <param name="roles">The server's roles. No list at all, when no overwrite needed one.</param>
    private static void AppendName(StringBuilder sb, ulong id, JsonElement roles)
    {
        // Anything else than a list, or nothing at all, fails in EnumerateArray rather than reading as "no such role".
        if (roles.ValueKind != JsonValueKind.Undefined)
        {
            foreach (var role in roles.EnumerateArray())
            {
                if (role.GetProperty("id"u8).GetId() == id)
                {
                    role.GetProperty("name"u8).AppendTextTo(sb);
                    return;
                }
            }
        }

        sb.Append("(unknown)");
    }
}
