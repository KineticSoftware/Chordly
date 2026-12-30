using System.ComponentModel;
using Chordly.Access;
using Chordly.Common;
using Chordly.Invites;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Invites;

[McpServerToolType]
[ToolGroup("Invites")]
public sealed class InviteTools(RestClient rest, GuildResolver guilds)
{
    private const int DefaultMaxAgeSeconds = 86400;
    private const int MaxMaxAgeSeconds = 604800;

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
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var age = ToolArguments.OptionalRange(maxAge, 0, MaxMaxAgeSeconds, nameof(maxAge)) ?? DefaultMaxAgeSeconds;
        var uses = ToolArguments.OptionalRange(maxUses, 0, 100, nameof(maxUses)) ?? 0;
        var targets = SnowflakeParser.List(targetUserIds, nameof(targetUserIds));
        var roles = ToolArguments.Ids(roleIds, nameof(roleIds));
        if (roles.Contains(guild.Value))
        {
            throw new McpException("The @everyone role cannot be given by an invite.");
        }

        var properties = new InviteProperties
        {
            MaxAge = age,
            MaxUses = uses,
            Temporary = temporary,
            Unique = unique,
            TargetUsers = targets.Count == 0 ? null : InviteTargetUsersProperties.FromEnumerable(targets),
            RoleIds = roles.Length == 0 ? null : roles,
        };
        var invite = await DiscordErrors.RunAsync(() => InviteCreation.CreateAsync(rest, guild, channel, properties, reason, cancellationToken));

        return InviteText.Created(invite.Code, age, uses, temporary == true, targets, roles);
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
    [RequiresDiscordPermissions(Optional = Permissions.ManageGuild | Permissions.ViewAuditLog | Permissions.ViewChannel | Permissions.ManageChannels,
        When = "Listing needs Manage Server or View Audit Log for the whole server's invites, or View Channels and Manage Channels with a channelId. Looking up one inviteCode needs no permission and works for any public invite, but not for one that only some people may use, unless the bot made it or is one of them")]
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
        var scheduledEvent = ScheduledEventId.Optional(eventId, nameof(eventId));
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
        var channel = ChannelId.Optional(channelId, nameof(channelId));

        return InviteText.List(await DiscordErrors.RunAsync(() => InviteLookup.ListAsync(rest, guild, channel, cancellationToken)));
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
    [RequiresDiscordPermissions(Optional = Permissions.ManageGuild, When = "An invite the bot made itself needs no permission; any other needs Manage Server")]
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
        var code = InviteCodes.Parse(inviteCode);
        var add = SnowflakeParser.List(addUserIds, nameof(addUserIds));
        var remove = SnowflakeParser.List(removeUserIds, nameof(removeUserIds));
        var replace = SnowflakeParser.List(replaceUserIds, nameof(replaceUserIds));
        InviteTargets.Check(add, remove, replace);

        await DiscordErrors.RunAsync(async () =>
        {
            await InviteLookup.RequireInServerAsync(rest, guild, code, cancellationToken);
            await InviteTargets.ApplyAsync(rest, code, add, remove, replace, cancellationToken);
        });

        return InviteText.Retargeted(code, add.Count, remove.Count, replace.Count);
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
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ManageChannels, Optional = Permissions.ManageGuild, When = "Manage Channels is enough for invites of channels the bot can manage, except one that only some people may use, unless the bot made it or is one of them; Manage Server covers every invite")]
    [Description("Revokes an invite, so its link stops working")]
    public async Task<string> DeleteInvite(
        [Description("The invite's code, or its full discord.gg URL")] string inviteCode,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var code = InviteCodes.Parse(inviteCode);

        await DiscordErrors.RunAsync(async () =>
        {
            await InviteLookup.RequireInServerAsync(rest, guild, code, cancellationToken);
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
    private async Task<string> DescribeInviteAsync(string inviteCode, bool? withCounts, bool withTargetUsers, ScheduledEventId? scheduledEvent, CancellationToken cancellationToken)
    {
        var code = InviteCodes.Parse(inviteCode);
        var invite = await DiscordErrors.RunAsync(() => rest.GetInviteAsync(code, withCounts ?? true, withExpiration: true, guildScheduledEventId: scheduledEvent?.Value, cancellationToken: cancellationToken), nameof(GetInvites));
        var targets = withTargetUsers ? await TargetUsersTextAsync(code, cancellationToken) : null;
        return InviteText.Details(invite, targets);
    }

    /// <summary>Describes who an invite is restricted to and how the last change to that list went.</summary>
    /// <param name="code">The invite code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text; a note instead when Discord refuses to say.</returns>
    private async Task<string> TargetUsersTextAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            return InviteText.Targets(await ListTargetUsersAsync(code, cancellationToken), await TargetUsersJobAsync(code, cancellationToken));
        }
        catch (McpException ex)
        {
            return $"not available ({ex.Message})";
        }
    }

    /// <summary>The users an invite is restricted to, at most one more than are listed.</summary>
    /// <param name="code">The invite code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Their IDs; empty when it is for everyone.</returns>
    private async Task<List<ulong>> ListTargetUsersAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            return await DiscordErrors.RunAsync(
                async () => await rest.GetInviteTargetUsersAsync(code, cancellationToken: cancellationToken).Take(InviteText.MaxListedTargets + 1).ToListAsync(cancellationToken), nameof(GetInvites));
        }
        catch (McpException ex) when (ex.InnerException is RestException { Error.Code: 10129 })
        {
            // "Unknown invite target users": the invite has none, or the last one was taken off.
            return [];
        }
    }

    /// <summary>How the last job on an invite's user list went.</summary>
    /// <param name="code">The invite code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The job, or null when the list has none.</returns>
    private async Task<InviteTargetUsersJobStatus?> TargetUsersJobAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            return await DiscordErrors.RunAsync(() => rest.GetInviteTargetUsersJobStatusAsync(code, cancellationToken: cancellationToken), nameof(GetInvites));
        }
        catch (McpException ex) when (ex.InnerException is RestException { Error.Code: 10124 })
        {
            // "Unknown invite target users job". Not every change starts one: adding a single user does not.
            return null;
        }
    }
}
