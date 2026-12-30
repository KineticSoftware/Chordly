using System.ComponentModel;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Identity;
using Chordly.Members;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Members;

/// <summary>Members of a server: look them up and change them (nickname, roles, timeout, voice state).</summary>
[McpServerToolType]
[ToolGroup("Members")]
public sealed class MemberTools(RestClient rest, GuildResolver guilds, BotUser bot, IDiscordReads reads)
{
    /// <summary>
    /// Look up server members. Give userId for one member (a user who has left is described from their account), or query to find members
    /// whose username or nickname starts with it (candidates come with their IDs, for pings like &lt;@id&gt;), or roleId to list the
    /// members who have that role (Discord has no role lookup, so the bot scans the member list; it needs the Server Members intent), or
    /// neither to list a page of members. includeVoiceState adds whether the member is in a voice channel and muted, deafened or
    /// suppressed
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="userId">Discord user ID of one member</param>
    /// <param name="query">Start of a username or nickname</param>
    /// <param name="limit">With query, a page or roleId: how many members to return (1-1000, default 10)</param>
    /// <param name="after">With a page or roleId: only members with an ID after this one</param>
    /// <param name="includeVoiceState">With userId: also report the voice state</param>
    /// <param name="roleId">ID of a role: list the members who have it</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_members", Title = "Get members", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Optional = Permissions.ViewChannel, When = "Listing a page of members, or the members of a role (`roleId`), also needs the Server Members intent switched on for the bot in the Developer Portal")]
    [Description("Look up server members. Give userId for one member (a user who has left is described from their account), or query to find members whose username or nickname starts with it (candidates come with their IDs, for pings like <@id>), " +
        "or roleId to list the members who have that role (Discord has no role lookup, so the bot scans the member list, up to 20000 members per call, and says where to continue; it needs the Server Members intent), or neither to list a page of members. includeVoiceState adds whether the member is in a voice channel and muted, deafened or suppressed")]
    public async Task<string> GetMembers(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Discord user ID of one member")] string? userId = null,
        [Description("Start of a username or nickname")] string? query = null,
        [Description("With query, a page or roleId: how many members to return (1-1000, default 10)")] int limit = 10,
        [Description("With a page or roleId: only members with an ID after this one")] string? after = null,
        [Description("With userId: also report the voice state")] bool includeVoiceState = false,
        [Description("ID of a role: list the members who have it")] string? roleId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var user = UserId.Optional(userId, nameof(userId));
        var after_ = UserId.Optional(after, nameof(after));
        var text = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        ToolArguments.Range(limit, 1, MemberLookup.MaxMembers, nameof(limit));
        if (user is not null && text is not null)
        {
            throw new McpException("Give userId or query, not both.");
        }

        if (includeVoiceState && user is null)
        {
            throw new McpException("includeVoiceState needs userId.");
        }

        var role = RoleId.Optional(roleId, nameof(roleId));
        if (role is not null && (user is not null || text is not null))
        {
            throw new McpException("Give roleId on its own (with limit and after); it cannot be combined with userId or query.");
        }

        if (role?.Value == guild.Value)
        {
            throw new McpException("Every member has the @everyone role; leave roleId out to list a page of members.");
        }

        if (role is { } wanted)
        {
            return await DiscordErrors.RunAsync(() => RoleMembers.ListAsync(rest, guild, wanted, limit, after_, cancellationToken), refusedNote: DiscordErrors.MembersIntentNote);
        }

        if (user is { } id)
        {
            return await DiscordErrors.RunAsync(() => MemberLookup.DescribeAsync(rest, guild, id, includeVoiceState, cancellationToken));
        }

        return text is not null
            ? await DiscordErrors.RunAsync(() => MemberLookup.SearchAsync(rest, guild, text, limit, cancellationToken))
            : await DiscordErrors.RunAsync(() => MemberLookup.PageAsync(reads, guild, limit, after_, cancellationToken), refusedNote: DiscordErrors.MembersIntentNote);
    }

    /// <summary>
    /// Change one member: nickname (empty resets it), addRoleIds and removeRoleIds (comma-separated), timeoutMinutes (1-40320; 0 ends a
    /// timeout), voiceChannelId (move them to that voice channel; empty disconnects them), mute and deafen (server-wide, while in voice),
    /// bypassVerification (let them past the server's verification checks). Give only the fields to change
    /// </summary>
    /// <param name="userId">ID of the member</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="nickname">New nickname (at most 32 characters). Empty resets it to the username</param>
    /// <param name="addRoleIds">Comma-separated role IDs to give</param>
    /// <param name="removeRoleIds">Comma-separated role IDs to take away</param>
    /// <param name="timeoutMinutes">Time out for this many minutes (1-40320 = 28 days). 0 ends a timeout</param>
    /// <param name="voiceChannelId">Voice channel to move the member to. Empty string disconnects them</param>
    /// <param name="mute">Server-mute (true) or unmute (false)</param>
    /// <param name="deafen">Server-deafen (true) or undeafen (false)</param>
    /// <param name="bypassVerification">true to let the member past the server's verification level and membership screening, false to take that away</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "edit_member", Title = "Edit member", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(
        Optional = Permissions.ManageNicknames | Permissions.ChangeNickname | Permissions.ManageRoles | Permissions.ModerateUsers | Permissions.MoveUsers | Permissions.MuteUsers | Permissions.DeafenUsers,
        When = "Only the fields given need their permission: nickname needs Manage Nicknames (Change Nickname for the bot itself), role changes Manage Roles, timeoutMinutes Moderate Members, voiceChannelId Move Members, mute Mute Members, deafen Deafen Members, bypassVerification Manage Server or Manage Roles. Role hierarchy applies")]
    [Description("Change one member: nickname (empty resets it), addRoleIds and removeRoleIds (comma-separated), timeoutMinutes (1-40320; 0 ends a timeout), voiceChannelId (move them to that voice channel; empty disconnects them), mute and deafen (server-wide, while in voice), bypassVerification (let them past the server's verification checks). Give only the fields to change")]
    public async Task<string> EditMember(
        [Description("ID of the member")] string userId,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("New nickname (at most 32 characters). Empty resets it to the username")] string? nickname = null,
        [Description("Comma-separated role IDs to give")] string? addRoleIds = null,
        [Description("Comma-separated role IDs to take away")] string? removeRoleIds = null,
        [Description("Time out for this many minutes (1-40320 = 28 days). 0 ends a timeout")] int? timeoutMinutes = null,
        [Description("Voice channel to move the member to. Empty string disconnects them")] string? voiceChannelId = null,
        [Description("Server-mute (true) or unmute (false)")] bool? mute = null,
        [Description("Server-deafen (true) or undeafen (false)")] bool? deafen = null,
        [Description("true to let the member past the server's verification level and membership screening, false to take that away")] bool? bypassVerification = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var user = UserId.Require(userId, nameof(userId));
        var edit = MemberEdit.Read(guild, nickname, addRoleIds, removeRoleIds, timeoutMinutes, voiceChannelId, mute, deafen, bypassVerification);

        var (member, changes) = await DiscordErrors.RunAsync(() => edit.SendAsync(rest, bot, guild, user, reason, cancellationToken));

        return $"Updated {member.Username} (ID: {userId.Trim()}): {string.Join("; ", changes)}.";
    }

    /// <summary>
    /// Let a member speak on a live stage (suppress = false) or move them back to the audience (suppress = true). Leave userId out for
    /// the bot itself. For server-mute and server-deafen in ordinary voice channels use edit_member
    /// </summary>
    /// <param name="channelId">Stage channel ID the member is in</param>
    /// <param name="suppress">true moves them to the audience, false lets them speak</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="userId">The member. Leave out for the bot itself</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "edit_voice_state", Title = "Edit stage voice state", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ViewChannel, Optional = Permissions.MuteUsers | Permissions.RequestToSpeak, When = "Un-suppressing someone else needs Mute Members; for the bot itself Request to Speak (or Mute Members)")]
    [Description("Let a member speak on a live stage (suppress = false) or move them back to the audience (suppress = true). Leave userId out for the bot itself. For server-mute and server-deafen in ordinary voice channels use edit_member")]
    public async Task<string> EditVoiceState(
        [Description("Stage channel ID the member is in")] string channelId,
        [Description("true moves them to the audience, false lets them speak")] bool suppress,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("The member. Leave out for the bot itself")] string? userId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var user = UserId.Optional(userId, nameof(userId));

        await DiscordErrors.RunAsync(async () =>
        {
            if (await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken) is not StageGuildChannel)
            {
                throw new McpException($"Channel {channel} is not a stage channel.");
            }

            if (user is { } member)
            {
                await rest.ModifyGuildUserVoiceStateAsync(guild.Value, channel.Value, member.Value, o => o.Suppress = suppress, cancellationToken: cancellationToken);
            }
            else
            {
                await rest.ModifyCurrentGuildUserVoiceStateAsync(guild.Value, o => { o.ChannelId = channel.Value; o.Suppress = suppress; }, cancellationToken: cancellationToken);
            }
        });

        return $"{(string.IsNullOrWhiteSpace(userId) ? "The bot" : $"User {userId.Trim()}")} is now {(suppress ? "in the audience" : "allowed to speak")} on stage channel {channelId.Trim()}.";
    }
}
