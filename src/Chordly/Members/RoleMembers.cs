using System.Globalization;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Members;

/// <summary>
/// The members who have one role. Discord has no such call, so this scans the member list in order of ID and keeps those with the
/// role. The scan is bounded (<see cref="MaxScan"/> members per call, which the members route's limit of 10 requests per 10 seconds
/// turns into about 20 seconds) and says where to continue. The documented per-role member counts end a scan from the start early:
/// a role nobody has needs none, and one stops once every holder has been found. Discord allows only a few reads of the counts in a
/// couple of minutes, so they are never waited for: without them the scan runs on and says the total is not shown.
/// </summary>
internal static class RoleMembers
{
    /// <summary>The most members one call looks at.</summary>
    internal const int MaxScan = 20000;

    /// <summary>
    /// For the counts: fail at once instead of waiting until Discord allows another read. A global limit is still waited out, as the
    /// members requests would wait for it anyway.
    /// </summary>
    private static readonly RestRequestProperties s_noWait = new() { RateLimitHandling = RestRateLimitHandling.RetryGlobal };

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

        // Only a scan from the start can end early by the total, so a continued one does not spend a read of the counts on it.
        var total = after is null ? await TotalAsync(rest, guild, role, cancellationToken) : null;
        var label = $"{name} (ID: {role})";
        if (total == 0)
        {
            return $"No members have the role {label}.";
        }

        var found = new List<MemberSummary>(Math.Min(limit, total ?? limit));
        var scanned = 0;
        var last = after ?? default;
        var from = after;
        while (true)
        {
            // Read in place: a page is about 700 KB, and only the few members with the role are wanted from it.
            using var page = await PageAsync(rest, guild, from, cancellationToken);
            var count = page.Root.GetArrayLength();
            foreach (var member in page.Root.EnumerateArray())
            {
                scanned++;
                last = new UserId(member.GetProperty("user"u8).GetProperty("id"u8).GetId());
                if (scanned % MemberLookup.MaxMembers == 0 && CallProgress.WantsReport(cancellationToken))
                {
                    await CallProgress.ReportAsync(scanned, MaxScan, $"Scanned {scanned} members, {found.Count} have the role so far", cancellationToken);
                }

                if (HasRole(member, role))
                {
                    if (found.Count == limit)
                    {
                        return Describe(found, label, total, after, scanned, last: null);
                    }

                    found.Add(MemberSummary.Read(member));

                    // Scanning from the start, so every holder has been seen once as many were found as the role has.
                    if (after is null && found.Count == total)
                    {
                        return Describe(found, label, total, after, scanned, last);
                    }
                }
            }

            // A page that is not full is the end of the member list.
            if (scanned >= MaxScan || count < MemberLookup.MaxMembers)
            {
                return Describe(found, label, total, after, scanned, last);
            }

            from = last;
        }
    }

    /// <summary>The text for what a scan found.</summary>
    /// <param name="found">The holders found.</param>
    /// <param name="label">The role's name and ID.</param>
    /// <param name="total">How many members have the role, or null when the counts were not read.</param>
    /// <param name="after">Where the scan started, or null for the start.</param>
    /// <param name="scanned">How many members were looked at.</param>
    /// <param name="last">
    /// ID of the last member looked at, or null when the scan stopped because more holders were found than asked for; the list then
    /// continues after the last holder shown.
    /// </param>
    /// <returns>The text.</returns>
    internal static string Describe(IReadOnlyList<MemberSummary> found, string label, int? total, UserId? after, int scanned, UserId? last)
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

        if (total is { } holders)
        {
            sb.Append('\n').Append(holders).Append(" members have this role in total.");
        }
        else if (after is null)
        {
            sb.Append("\nThe role's total is not shown: Discord limits how often it can be read.");
        }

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

    /// <summary>One page of the member list, in order of ID.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="after">Only members with an ID after this one, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer, for the caller to dispose.</returns>
    private static Task<PooledJson> PageAsync(RestClient rest, GuildId guild, UserId? after, CancellationToken cancellationToken)
        => RawRest.GetGuildListAsync(
            rest,
            $"/guilds/{guild}/members",
            guild,
            cancellationToken,
            after is { } id ? $"?limit={MemberLookup.MaxMembers}&after={id}" : $"?limit={MemberLookup.MaxMembers}");

    /// <summary>Whether a member has a role.</summary>
    /// <param name="member">The member as Discord sent it.</param>
    /// <param name="role">ID of the role.</param>
    /// <returns>True when the member has it.</returns>
    private static bool HasRole(JsonElement member, RoleId role)
    {
        foreach (var id in member.GetProperty("roles"u8).EnumerateArray())
        {
            if (id.GetId() == role.Value)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>How many members have a role, as Discord counts them.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The number, 0 when Discord does not list the role, or null when it does not allow another read of the counts yet.</returns>
    private static async Task<int?> TotalAsync(RestClient rest, GuildId guild, RoleId role, CancellationToken cancellationToken)
    {
        try
        {
            using var counts = await RawRest.GetPooledAsync(
                rest, $"/guilds/{guild}/roles/member-counts", cancellationToken, resource: new TopLevelResourceInfo(guild.Value), properties: s_noWait);
            var count = counts?.Root.Field(Encoding.UTF8.GetBytes(role.ToString(CultureInfo.InvariantCulture))) ?? default;
            return count.HasValue() ? count.GetInt32() : 0;
        }
        catch (RestRateLimitedException)
        {
            return null;
        }
    }

    /// <summary>The name of one of the server's roles.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The name.</returns>
    private static async Task<string> NameAsync(RestClient rest, GuildId guild, RoleId role, CancellationToken cancellationToken)
    {
        using var roles = await RawRest.GetGuildListAsync(rest, $"/guilds/{guild}/roles", guild, cancellationToken);
        foreach (var each in roles.Root.EnumerateArray())
        {
            if (each.GetProperty("id"u8).GetId() == role.Value)
            {
                return each.GetProperty("name"u8).GetString()!;
            }
        }

        throw new McpException($"Role {role} was not found in server {guild}.");
    }
}
