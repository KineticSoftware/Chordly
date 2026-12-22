using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Members;

/// <summary>Kicking and banning members, and listing and lifting bans.</summary>
[McpServerToolType]
[ToolGroup("Members")]
public sealed class ModerationTools(RestClient rest, GuildResolver guilds)
{
    private const int MaxBulkBan = 200;
    private const int MaxDeleteSeconds = 604800;

    private const int MaxBanListSize = 1000;

    /// <summary>
    /// Kicks a member from the server. The user can rejoin with a new invite
    /// </summary>
    /// <param name="userId">ID of the user to kick</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for kicking (visible in the audit log)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "kick_member", Title = "Kick member", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.KickUsers, When = "Role hierarchy applies; cannot act on the server owner")]
    [Description("Kicks a member from the server. The user can rejoin with a new invite")]
    public async Task<string> KickMember(
        [Description("ID of the user to kick")] string userId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for kicking (visible in the audit log)")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var user = SnowflakeParser.Require(userId, nameof(userId));

        var member = await DiscordErrors.RunAsync(async () =>
        {
            var found = await rest.GetGuildUserAsync(guild, user, cancellationToken: cancellationToken);
            await rest.KickGuildUserAsync(guild, user, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return $"Kicked user {member.Username} (ID: {userId.Trim()}) from the server";
    }

    /// <summary>
    /// Bans a user from the server, preventing them from rejoining, and optionally deletes their recent messages. Give userId for one
    /// user, or userIds (comma-separated, 2 to 200) to ban several in one call; the answer lists who could not be banned
    /// </summary>
    /// <param name="userId">ID of the user to ban</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="userIds">Several user IDs, comma-separated (2 to 200), instead of userId</param>
    /// <param name="deleteMessageSeconds">Delete the users' messages from this many seconds back (max 604800 = 7 days). 0 = no deletion</param>
    /// <param name="reason">Reason for the ban (visible in the audit log)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "ban_member", Title = "Ban member", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.BanUsers, Optional = Permissions.ManageGuild, When = "Role hierarchy applies; banning several users at once also needs Manage Server")]
    [Description("Bans a user from the server, preventing them from rejoining, and optionally deletes their recent messages. Give userId for one user, or userIds (comma-separated, 2 to 200) to ban several in one call; the answer lists who could not be banned")]
    public async Task<string> BanMember(
        [Description("ID of the user to ban")] string? userId = null,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Several user IDs, comma-separated (2 to 200), instead of userId")] string? userIds = null,
        [Description("Delete the users' messages from this many seconds back (max 604800 = 7 days). 0 = no deletion")] int? deleteMessageSeconds = null,
        [Description("Reason for the ban (visible in the audit log)")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var seconds = ToolArguments.OptionalRange(deleteMessageSeconds, 0, MaxDeleteSeconds, nameof(deleteMessageSeconds)) ?? 0;
        var suffix = seconds > 0 ? $" and deleted their messages from the last {seconds.ToString(CultureInfo.InvariantCulture)} seconds" : string.Empty;

        if (!string.IsNullOrWhiteSpace(userIds))
        {
            if (!string.IsNullOrWhiteSpace(userId))
            {
                throw new McpException("Give userId or userIds, not both.");
            }

            var users = SnowflakeParser.List(userIds, nameof(userIds));

            if (users.Count is < 2 or > MaxBulkBan)
            {
                throw new McpException($"userIds must name 2 to {MaxBulkBan} different users; use userId for one.");
            }

            var result = await DiscordErrors.RunAsync(() => rest.BanGuildUsersAsync(guild, users, seconds, ToolArguments.Reason(reason), cancellationToken));
            return $"Banned {result.BannedUsers.Count.ToString(CultureInfo.InvariantCulture)} of {users.Count.ToString(CultureInfo.InvariantCulture)} users{suffix}."
                + (result.FailedUsers.Count > 0 ? $" Could not ban: {string.Join(", ", result.FailedUsers)} (already banned, or above the bot in the role hierarchy)." : string.Empty);
        }

        var user = SnowflakeParser.Require(userId, nameof(userId));
        await DiscordErrors.RunAsync(() => rest.BanGuildUserAsync(guild, user, seconds, ToolArguments.Reason(reason), cancellationToken));

        return $"Banned user {userId.Trim()} from the server{suffix}";
    }

    /// <summary>
    /// Removes a ban from a user, allowing them to rejoin the server
    /// </summary>
    /// <param name="userId">ID of the user to unban</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for removing the ban (visible in the audit log)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "unban_member", Title = "Unban member", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.BanUsers)]
    [Description("Removes a ban from a user, allowing them to rejoin the server")]
    public async Task<string> UnbanMember(
        [Description("ID of the user to unban")] string userId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for removing the ban (visible in the audit log)")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var user = SnowflakeParser.Require(userId, nameof(userId));

        await DiscordErrors.RunAsync(() => rest.UnbanGuildUserAsync(guild, user, ToolArguments.Reason(reason), cancellationToken));

        return $"Unbanned user {userId.Trim()}";
    }

    /// <summary>
    /// List the banned users of the server with their ban reasons, or give userId to check whether one user is banned
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="userId">Check this one user</param>
    /// <param name="limit">Maximum number of results to return (default 50, at most 1000)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_bans", Title = "Get bans", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.BanUsers)]
    [Description("List the banned users of the server with their ban reasons, or give userId to check whether one user is banned")]
    public async Task<string> GetBans(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Check this one user")] string? userId = null,
        [Description("Maximum number of results to return (default 50, at most 1000)")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var user = SnowflakeParser.Optional(userId, nameof(userId));
        var count = ToolArguments.OptionalRange(limit, 1, MaxBanListSize, nameof(limit)) ?? 50;

        if (user is { } id)
        {
            try
            {
                var ban = await DiscordErrors.RunAsync(() => rest.GetGuildBanAsync(guild, id, cancellationToken: cancellationToken));
                return $"User {ban.User.Username} (ID: {ban.User.Id}) is banned. Reason: {ban.Reason ?? "none given"}";
            }
            catch (McpException ex) when (ex.InnerException is RestException { StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                return $"User {userId!.Trim()} is not banned.";
            }
        }

        var bans = await DiscordErrors.RunAsync(async () =>
            await rest.GetGuildBansAsync(guild, new PaginationProperties<ulong> { BatchSize = Math.Min(count, 1000) }).Take(count).ToListAsync(cancellationToken));

        return bans.Count == 0
            ? "No banned users found."
            : ListText.Build(
                "banned users",
                bans.Count,
                bans,
                static (sb, b) => sb.Append("- ").Append(b.User.Username).Append(" (ID: ").Append(b.User.Id).Append(") | Reason: ").Append(b.Reason ?? "none given"));
    }
}
