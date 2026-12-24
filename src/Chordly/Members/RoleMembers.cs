using System.Globalization;
using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Members;

/// <summary>
/// The members who have one role. Discord has no such call, so this scans the member list in order of ID and keeps those with the
/// role. The scan is bounded (<see cref="MaxScan"/> members per call, which the members route's limit of 10 requests per 10 seconds
/// turns into about 20 seconds) and says where to continue. The documented per-role member counts end it early: a role nobody has
/// needs no scan, and a scan from the start stops once every holder has been found.
/// </summary>
internal static class RoleMembers
{
    /// <summary>The most members one call looks at.</summary>
    internal const int MaxScan = 20000;

    /// <summary>Lists the members who have a role.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role.</param>
    /// <param name="limit">How many members to return at most.</param>
    /// <param name="after">Only members with an ID after this one, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model: the holders found, the role's total and where to continue.</returns>
    public static async Task<string> ListAsync(RestClient rest, GuildId guild, RoleId role, int limit, UserId? after, CancellationToken cancellationToken)
    {
        var name = await NameAsync(rest, guild, role, cancellationToken);
        var counts = await RawRest.GetAsync(rest, $"/guilds/{guild}/roles/member-counts", cancellationToken);
        var total = counts?[role.ToString(CultureInfo.InvariantCulture)]?.GetValue<int>() ?? 0;
        var label = $"{name} (ID: {role})";
        if (total == 0)
        {
            return $"No members have the role {label}.";
        }

        var found = new List<GuildUser>(Math.Min(limit, total));
        var scanned = 0;
        ulong last = after?.Value ?? 0;
        var more = false;
        var pages = MemberLookup.Members(rest, guild, after, MemberLookup.MaxMembers);
        await foreach (var member in pages.WithCancellation(cancellationToken))
        {
            scanned++;
            last = member.Id;
            if (scanned % MemberLookup.MaxMembers == 0 && CallProgress.WantsReport(cancellationToken))
            {
                await CallProgress.ReportAsync(scanned, MaxScan, $"Scanned {scanned} members, {found.Count} have the role so far", cancellationToken);
            }

            if (member.RoleIds.Contains(role.Value))
            {
                if (found.Count == limit)
                {
                    more = true;
                    break;
                }

                found.Add(member);

                // Scanning from the start, so every holder has been seen once as many were found as the role has.
                if (after is null && found.Count == total && found.Count <= limit)
                {
                    break;
                }
            }

            if (scanned >= MaxScan)
            {
                break;
            }
        }

        return Describe(found, label, total, after, scanned, more ? null : new UserId(last));
    }

    /// <summary>The text for what a scan found.</summary>
    /// <param name="found">The holders found.</param>
    /// <param name="label">The role's name and ID.</param>
    /// <param name="total">How many members have the role.</param>
    /// <param name="after">Where the scan started, or null for the start.</param>
    /// <param name="scanned">How many members were looked at.</param>
    /// <param name="last">
    /// ID of the last member looked at, or null when the scan stopped because more holders were found than asked for; the list then
    /// continues after the last holder shown.
    /// </param>
    /// <returns>The text.</returns>
    internal static string Describe(IReadOnlyList<GuildUser> found, string label, int total, UserId? after, int scanned, UserId? last)
    {
        var sb = StringBuilders.Rent();
        if (found.Count == 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"None of the {scanned} members scanned");
            if (after is { } start)
            {
                sb.Append(CultureInfo.InvariantCulture, $" after {start}");
            }

            sb.Append(CultureInfo.InvariantCulture, $" have the role {label}.");
        }
        else
        {
            MemberText.AppendList(sb, $"members with the role {label}", found);
        }

        sb.Append(CultureInfo.InvariantCulture, $"\n{total} members have this role in total.");
        if (last is null)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nThere are more: call again with after={found[^1].Id}.");
        }
        else if (scanned >= MaxScan)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nStopped after scanning {scanned} members (up to ID {last}), not the whole list: call again with after={last} to continue.");
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The name of one of the server's roles.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The name.</returns>
    private static async Task<string> NameAsync(RestClient rest, GuildId guild, RoleId role, CancellationToken cancellationToken)
    {
        var roles = await rest.GetGuildRolesAsync(guild.Value, cancellationToken: cancellationToken);
        for (var i = 0; i < roles.Count; i++)
        {
            if (roles[i].Id == role.Value)
            {
                return roles[i].Name;
            }
        }

        throw new McpException($"Role {role} was not found in server {guild}.");
    }
}
