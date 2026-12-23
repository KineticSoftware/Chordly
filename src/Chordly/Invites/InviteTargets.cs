using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Invites;

/// <summary>Who an invite is restricted to.</summary>
internal static class InviteTargets
{
    /// <summary>Checks that the lists ask for one kind of change.</summary>
    /// <param name="add">Users to add.</param>
    /// <param name="remove">Users to remove.</param>
    /// <param name="replace">Users that become the whole list.</param>
    public static void Check(List<ulong> add, List<ulong> remove, List<ulong> replace)
    {
        if (replace.Count > 0 && (add.Count > 0 || remove.Count > 0))
        {
            throw new McpException("replaceUserIds cannot be combined with addUserIds or removeUserIds.");
        }

        if (replace.Count == 0 && add.Count == 0 && remove.Count == 0)
        {
            throw new McpException("Give at least one of addUserIds, removeUserIds or replaceUserIds.");
        }

        if (add.Count > 0 && remove.Count > 0 && new HashSet<ulong>(add).Overlaps(remove))
        {
            throw new McpException("The same user is in both addUserIds and removeUserIds.");
        }
    }

    /// <summary>Makes the change: the new list, or the additions and then the removals.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="code">The invite code.</param>
    /// <param name="add">Users to add.</param>
    /// <param name="remove">Users to remove.</param>
    /// <param name="replace">Users that become the whole list.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task ApplyAsync(RestClient rest, string code, List<ulong> add, List<ulong> remove, List<ulong> replace, CancellationToken cancellationToken)
    {
        if (replace.Count > 0)
        {
            await rest.UpdateInviteTargetUsersAsync(code, InviteTargetUsersProperties.FromEnumerable(replace), cancellationToken: cancellationToken);
        }

        await ChangeAsync(rest, code, add, "add", cancellationToken);
        await ChangeAsync(rest, code, remove, "delete", cancellationToken);
    }

    /// <summary>Adds users to, or removes users from, an invite's list: one user by its own route, several in bulk.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="code">The invite code.</param>
    /// <param name="users">The users to change; nothing happens for an empty list.</param>
    /// <param name="verb">add or delete.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private static async Task ChangeAsync(RestClient rest, string code, List<ulong> users, string verb, CancellationToken cancellationToken)
    {
        if (users.Count == 1)
        {
            await RawRest.SendEmptyAsync(rest, verb == "add" ? HttpMethod.Put : HttpMethod.Delete, $"/invites/{code}/target-users/{users[0]}", null, cancellationToken);
        }
        else if (users.Count > 1)
        {
            var ids = new JsonArray();
            foreach (var user in users)
            {
                ids.Add((JsonNode?)JsonValue.Create(user.ToString(CultureInfo.InvariantCulture)));
            }

            await RawRest.SendAsync(rest, HttpMethod.Post, $"/invites/{code}/target-users/bulk-{verb}", new JsonObject { ["user_ids"] = ids }, null, cancellationToken);
        }
    }
}
