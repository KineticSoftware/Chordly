using Chordly.Invites;
using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Invites;

[McpServerToolType]
[ToolGroup("Invites")]
public sealed partial class InviteTools(RestClient rest, GuildResolver guilds)
{
    private const int DefaultMaxAgeSeconds = 86400;
    private const int MaxMaxAgeSeconds = 604800;
    private const int MaxListedTargets = 50;

    /// <summary>Matches a valid invite code.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex("^[A-Za-z0-9-]{2,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    /// <summary>
    /// Creates an invite link that leads to one channel
    /// </summary>
    /// <param name="channelId">Channel the invite leads to</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="maxAge">Duration in seconds before expiry (0 = never, default 86400 = 24h, at most 604800)</param>
    /// <param name="maxUses">Max number of uses (0 = unlimited, default 0, at most 100)</param>
    /// <param name="temporary">Whether members get temporary membership (removed when they disconnect unless given a role)</param>
    /// <param name="unique">Always make a new code instead of reusing an existing matching invite</param>
    /// <param name="targetUserIds">Comma-separated user IDs; only these people can use the invite</param>
    /// <param name="roleIds">Comma-separated role IDs that everyone who joins through the invite gets (the bot can only hand out roles it could give itself)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "create_invite", Title = "Create invite", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.CreateInstantInvite)]
    [Description("Creates an invite link that leads to one channel")]
    public async Task<string> CreateInvite(
        [Description("Channel the invite leads to")] string channelId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Duration in seconds before expiry (0 = never, default 86400 = 24h, at most 604800)")] int? maxAge = null,
        [Description("Max number of uses (0 = unlimited, default 0, at most 100)")] int? maxUses = null,
        [Description("Whether members get temporary membership (removed when they disconnect unless given a role)")] bool? temporary = null,
        [Description("Always make a new code instead of reusing an existing matching invite")] bool? unique = null,
        [Description("Comma-separated user IDs; only these people can use the invite")] string? targetUserIds = null,
        [Description("Comma-separated role IDs that everyone who joins through the invite gets (the bot can only hand out roles it could give itself)")] string? roleIds = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        var age = ToolArguments.OptionalRange(maxAge, 0, MaxMaxAgeSeconds, nameof(maxAge)) ?? DefaultMaxAgeSeconds;
        var uses = ToolArguments.OptionalRange(maxUses, 0, 100, nameof(maxUses)) ?? 0;
        var targets = SnowflakeParser.List(targetUserIds, nameof(targetUserIds));
        var roles = ToolArguments.Ids(roleIds, nameof(roleIds));
        if (roles.Contains(guild))
        {
            throw new McpException("The @everyone role cannot be given by an invite.");
        }

        var invite = await DiscordErrors.RunAsync(async () =>
        {
            var target = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
            if (target is CategoryGuildChannel)
            {
                throw new McpException("This channel type does not support invites.");
            }

            return await rest.CreateGuildChannelInviteAsync(
                channel,
                new InviteProperties { MaxAge = age, MaxUses = uses, Temporary = temporary, Unique = unique, TargetUsers = targets.Count == 0 ? null : InviteTargetUsersProperties.FromEnumerable(targets), RoleIds = roles.Length == 0 ? null : roles },
                ToolArguments.Reason(reason),
                cancellationToken);
        });

        return $"Created invite: https://discord.gg/{invite.Code}"
            + $"\n  • Max Age: {(age == 0 ? "Never expires" : age.ToString(CultureInfo.InvariantCulture) + "s")}"
            + $"\n  • Max Uses: {(uses == 0 ? "Unlimited" : uses.ToString(CultureInfo.InvariantCulture))}"
            + $"\n  • Temporary membership: {temporary == true}"
            + (targets.Count == 0 ? string.Empty : $"\n  • Only usable by: {string.Join(", ", targets)}")
            + (roles.Length == 0 ? string.Empty : $"\n  • Gives roles: {string.Join(", ", roles)}");
    }

    /// <summary>
    /// Look up one invite (give inviteCode: a code or discord.gg link; works for any public invite), or list the active invites of the
    /// server with their statistics, or only those of one channel (channelId)
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="inviteCode">The invite's code, or its full discord.gg URL to look up one invite</param>
    /// <param name="channelId">Only list the invites of this channel</param>
    /// <param name="withCounts">With inviteCode: include approximate member counts (default true)</param>
    /// <param name="withTargetUsers">With inviteCode: also show who the invite is restricted to and the state of the last change to that list</param>
    /// <param name="eventId">With inviteCode: ID of a scheduled event the invite points to, to show that event</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_invites", Title = "Get invites", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Optional = Permissions.ManageGuild | Permissions.ViewChannel | Permissions.ManageChannels,
        When = "Listing needs Manage Server for the whole server's invites, or View Channels and Manage Channels with a channelId. Looking up one inviteCode needs no permission and works for any public invite")]
    [Description("Look up one invite (give inviteCode: a code or discord.gg link; works for any public invite), or list the active invites of the server with their statistics, or only those of one channel (channelId)")]
    public async Task<string> GetInvites(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("The invite's code, or its full discord.gg URL to look up one invite")] string? inviteCode = null,
        [Description("Only list the invites of this channel")] string? channelId = null,
        [Description("With inviteCode: include approximate member counts (default true)")] bool? withCounts = null,
        [Description("With inviteCode: also show who the invite is restricted to and the state of the last change to that list")] bool? withTargetUsers = null,
        [Description("With inviteCode: ID of a scheduled event the invite points to, to show that event")] string? eventId = null,
        CancellationToken cancellationToken = default)
    {
        var scheduledEvent = SnowflakeParser.Optional(eventId, nameof(eventId));
        if (scheduledEvent is not null && string.IsNullOrWhiteSpace(inviteCode))
        {
            throw new McpException("eventId goes with inviteCode: it shows the event that one invite points to.");
        }

        if (!string.IsNullOrWhiteSpace(inviteCode))
        {
            if (!string.IsNullOrWhiteSpace(channelId))
            {
                throw new McpException("Give inviteCode to look up one invite, or channelId to list a channel's invites, not both.");
            }

            return await DescribeInviteAsync(inviteCode, withCounts, withTargetUsers == true, scheduledEvent, cancellationToken);
        }

        var guild = guilds.Resolve(guildId);
        var channel = SnowflakeParser.Optional(channelId, nameof(channelId));

        var invites = await DiscordErrors.RunAsync<IReadOnlyList<RestInvite>>(async () =>
        {
            if (channel is { } only)
            {
                await ChannelDescriptions.GetInGuildAsync(rest, guild, only, cancellationToken);
                return await rest.GetGuildChannelInvitesAsync(only, cancellationToken: cancellationToken);
            }

            return [.. await rest.GetGuildInvitesAsync(guild, cancellationToken: cancellationToken)];
        });

        return invites.Count == 0
            ? "No active invites found on this server."
            : $"Retrieved {invites.Count.ToString(CultureInfo.InvariantCulture)} active invites:\n" + string.Join('\n', invites.Select(Line));
    }

    /// <summary>
    /// Change who an invite is restricted to: add people (addUserIds), remove people (removeUserIds), or replace the whole list (replaceUserIds)
    /// </summary>
    /// <param name="inviteCode">The invite's code, or its full discord.gg URL</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="addUserIds">Comma-separated user IDs to let use the invite</param>
    /// <param name="removeUserIds">Comma-separated user IDs to stop from using the invite</param>
    /// <param name="replaceUserIds">Comma-separated user IDs that become the whole list; cannot be combined with add or remove</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "edit_invite_targets", Title = "Edit who an invite is for", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Optional = Permissions.CreateInstantInvite | Permissions.ManageGuild, When = "Not verified live: Discord does not say which permission it checks")]
    [Description("Change who an invite is restricted to: add people (addUserIds), remove people (removeUserIds), or replace the whole list (replaceUserIds). " +
        "Bigger lists are processed in the background; get_invites with withTargetUsers shows how far it got")]
    public async Task<string> EditInviteTargets(
        [Description("The invite's code, or its full discord.gg URL")] string inviteCode,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Comma-separated user IDs to let use the invite")] string? addUserIds = null,
        [Description("Comma-separated user IDs to stop from using the invite")] string? removeUserIds = null,
        [Description("Comma-separated user IDs that become the whole list; cannot be combined with add or remove")] string? replaceUserIds = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var code = ParseCode(inviteCode);
        var add = SnowflakeParser.List(addUserIds, nameof(addUserIds));
        var remove = SnowflakeParser.List(removeUserIds, nameof(removeUserIds));
        var replace = SnowflakeParser.List(replaceUserIds, nameof(replaceUserIds));
        if (replace.Count > 0 && (add.Count > 0 || remove.Count > 0))
        {
            throw new McpException("replaceUserIds cannot be combined with addUserIds or removeUserIds.");
        }

        if (replace.Count == 0 && add.Count == 0 && remove.Count == 0)
        {
            throw new McpException("Give at least one of addUserIds, removeUserIds or replaceUserIds.");
        }

        if (add.Intersect(remove).Any())
        {
            throw new McpException("The same user is in both addUserIds and removeUserIds.");
        }

        await DiscordErrors.RunAsync(async () =>
        {
            var found = await rest.GetInviteAsync(code, cancellationToken: cancellationToken);
            if (found.Guild?.Id is { } owner && owner != guild)
            {
                throw new McpException($"Invite {code} does not belong to server {guild}.");
            }

            if (replace.Count > 0)
            {
                await rest.UpdateInviteTargetUsersAsync(code, InviteTargetUsersProperties.FromEnumerable(replace), cancellationToken: cancellationToken);
            }

            await ChangeAsync(code, add, "add", cancellationToken);
            await ChangeAsync(code, remove, "delete", cancellationToken);
        });

        return replace.Count > 0
            ? $"Invite {code} is now restricted to {replace.Count.ToString(CultureInfo.InvariantCulture)} users."
            : $"Invite {code}: added {add.Count.ToString(CultureInfo.InvariantCulture)} and removed {remove.Count.ToString(CultureInfo.InvariantCulture)} users. Large lists finish in the background (see get_invites with withTargetUsers).";
    }

    /// <summary>Adds users to, or removes users from, an invite's list: one user by its own route, several in bulk.</summary>
    /// <param name="code">The invite code.</param>
    /// <param name="users">The users to change; nothing happens for an empty list.</param>
    /// <param name="verb">add or delete.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when Discord has answered.</returns>
    private async Task ChangeAsync(string code, List<ulong> users, string verb, CancellationToken cancellationToken)
    {
        if (users.Count == 1)
        {
            await RawRest.SendEmptyAsync(rest, verb == "add" ? HttpMethod.Put : HttpMethod.Delete, $"/invites/{code}/target-users/{users[0]}", null, cancellationToken);
        }
        else if (users.Count > 1)
        {
            var body = new System.Text.Json.Nodes.JsonObject { ["user_ids"] = new System.Text.Json.Nodes.JsonArray([.. users.Select(u => System.Text.Json.Nodes.JsonValue.Create(u.ToString(CultureInfo.InvariantCulture)))]) };
            await RawRest.SendAsync(rest, HttpMethod.Post, $"/invites/{code}/target-users/bulk-{verb}", body, null, cancellationToken);
        }
    }

    /// <summary>
    /// Revokes an invite, so its link stops working
    /// </summary>
    /// <param name="inviteCode">The invite's code, or its full discord.gg URL</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_invite", Title = "Delete invite", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ManageChannels, Optional = Permissions.ManageGuild, When = "Manage Channels is enough for invites of channels the bot can manage; Manage Server covers every invite")]
    [Description("Revokes an invite, so its link stops working")]
    public async Task<string> DeleteInvite(
        [Description("The invite's code, or its full discord.gg URL")] string inviteCode,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var code = ParseCode(inviteCode);

        await DiscordErrors.RunAsync(async () =>
        {
            var found = await rest.GetInviteAsync(code, cancellationToken: cancellationToken);
            if (found.Guild?.Id is { } owner && owner != guild)
            {
                throw new McpException($"Invite {code} does not belong to server {guild}.");
            }

            await rest.DeleteInviteAsync(code, ToolArguments.Reason(reason), cancellationToken);
        });

        return $"Successfully deleted invite: {code}";
    }

    /// <summary>Looks an invite up by its code and describes it.</summary>
    /// <param name="inviteCode">The invite code or link.</param>
    /// <param name="withCounts">Whether to include member counts; defaults to yes.</param>
    /// <param name="withTargetUsers">Whether to add the restricted user list and its job status.</param>
    /// <param name="scheduledEvent">ID of a scheduled event the invite points to, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    private async Task<string> DescribeInviteAsync(string inviteCode, bool? withCounts, bool withTargetUsers, ulong? scheduledEvent, CancellationToken cancellationToken)
    {
        var code = ParseCode(inviteCode);
        var invite = await DiscordErrors.RunAsync(() => rest.GetInviteAsync(code, withCounts ?? true, withExpiration: true, guildScheduledEventId: scheduledEvent, cancellationToken: cancellationToken), nameof(GetInvites));

        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"Invite: **{invite.Code}** (https://discord.gg/{invite.Code})\n");
        if (invite.Guild is { } guild)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Server: {guild.Name} (ID: {guild.Id})\n");
        }

        if (invite.Channel is IGuildChannel channel)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Channel: {channel.Name} (ID: {channel.Id})\n");
        }

        if (invite.Inviter is { } inviter)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Created by: {inviter.Username}\n");
        }

        if (invite.ApproximateUserCount is { } members)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Approximate members: {members}\n");
        }

        if (invite.ApproximatePresenceCount is { } online)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Approximate online: {online}\n");
        }

        if (invite.GuildScheduledEvent is { } scheduled)
        {
            sb.Append(CultureInfo.InvariantCulture, $"Event: {scheduled.Name} (ID: {scheduled.Id}) starts {scheduled.ScheduledStartTime:u}\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"Expires: {(invite.ExpiresAt is { } at ? at.ToString("u", CultureInfo.InvariantCulture) : "never")}");
        if (withTargetUsers)
        {
            sb.Append("\nOnly usable by: ").Append(await TargetUsersTextAsync(code, cancellationToken));
        }

        return sb.ToString();
    }

    /// <summary>Describes who an invite is restricted to and how the last change to that list went.</summary>
    /// <param name="code">The invite code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text; a note instead when Discord refuses to say.</returns>
    private async Task<string> TargetUsersTextAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            var users = await DiscordErrors.RunAsync(
                async () => await rest.GetInviteTargetUsersAsync(code, cancellationToken: cancellationToken).Take(MaxListedTargets + 1).ToListAsync(cancellationToken), nameof(GetInvites));
            var job = await DiscordErrors.RunAsync(() => rest.GetInviteTargetUsersJobStatusAsync(code, cancellationToken: cancellationToken), nameof(GetInvites));
            var list = users.Count == 0
                ? "everyone (no restriction)"
                : string.Join(", ", users.Take(MaxListedTargets)) + (users.Count > MaxListedTargets ? $" and more (first {MaxListedTargets} shown)" : string.Empty);
            return $"{list}\nLast change to the list: {job.Status} ({job.ProcessedUsers} of {job.TotalUsers} users){(job.ErrorMessage is { Length: > 0 } error ? ", error: " + error : string.Empty)}";
        }
        catch (McpException ex)
        {
            return $"not available ({ex.Message})";
        }
    }

    /// <summary>Takes the code out of an invite link, or accepts a bare code.</summary>
    /// <param name="input">A code or an invite link.</param>
    /// <returns>The invite code.</returns>
    internal static string ParseCode(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new McpException("inviteCode is required.");
        }

        var text = input.Trim();
        if (text.Contains('/', StringComparison.Ordinal))
        {
            // https://discord.gg/<code>, https://discord.com/invite/<code>, discord.gg/<code>
            var withScheme = text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text;
            if (Uri.TryCreate(withScheme, UriKind.Absolute, out var uri))
            {
                var path = uri.AbsolutePath.AsSpan().Trim('/');
                text = path[(path.LastIndexOf('/') + 1)..].ToString();
            }
        }

        return CodePattern().IsMatch(text) ? text : throw new McpException($"'{input}' is not a valid invite code or discord.gg link.");
    }

    /// <summary>One list line for an invite: link, channel, creator, uses and expiry.</summary>
    /// <param name="invite">The invite.</param>
    /// <returns>The line.</returns>
    private static string Line(RestInvite invite)
    {
        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"- https://discord.gg/{invite.Code}");
        if (invite.Channel is IGuildChannel channel)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | Channel: {channel.Name}");
        }

        if (invite.Inviter is { } inviter)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | By: {inviter.Username}");
        }

        sb.Append(CultureInfo.InvariantCulture, $" | Uses: {invite.Uses?.ToString(CultureInfo.InvariantCulture) ?? "?"}");
        sb.Append(" | Max Uses: ").Append(invite.MaxUses is null or 0 ? "Unlimited" : invite.MaxUses.Value.ToString(CultureInfo.InvariantCulture));
        sb.Append(" | Max Age: ").Append(invite.MaxAge is null or 0 ? "Never" : invite.MaxAge.Value.ToString(CultureInfo.InvariantCulture) + "s");
        return sb.ToString();
    }
}
