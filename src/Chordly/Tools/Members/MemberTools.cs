using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Identity;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Members;

/// <summary>Members of a server: look them up and change them (nickname, roles, timeout, voice state).</summary>
[McpServerToolType]
[ToolGroup("Members")]
public sealed class MemberTools(RestClient rest, GuildResolver guilds, BotUser bot)
{
    private const int MaxNicknameLength = 32;
    private const int MaxTimeoutMinutes = 40320;
    private const int MaxMemberPage = 1000;
    private const int MaxRoleScan = 20000;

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
        var user = SnowflakeParser.Optional(userId, nameof(userId));
        var after_ = SnowflakeParser.Optional(after, nameof(after));
        var text = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        ToolArguments.Range(limit, 1, MaxMemberPage, nameof(limit));
        if (user is not null && text is not null)
        {
            throw new McpException("Give userId or query, not both.");
        }

        if (includeVoiceState && user is null)
        {
            throw new McpException("includeVoiceState needs userId.");
        }

        var role = SnowflakeParser.Optional(roleId, nameof(roleId));
        if (role is not null && (user is not null || text is not null))
        {
            throw new McpException("Give roleId on its own (with limit and after); it cannot be combined with userId or query.");
        }

        if (role == guild)
        {
            throw new McpException("Every member has the @everyone role; leave roleId out to list a page of members.");
        }

        if (role is { } wanted)
        {
            return await DiscordErrors.RunAsync(() => ListRoleMembersAsync(guild, wanted, limit, after_, cancellationToken));
        }

        if (user is { } id)
        {
            return await DiscordErrors.RunAsync(() => DescribeOneAsync(guild, id, includeVoiceState, cancellationToken));
        }

        if (text is not null)
        {
            var found = await DiscordErrors.RunAsync(() => SearchAsync(guild, text, limit, cancellationToken));
            return found.Count == 0
                ? $"No members found matching '{text}'. Search matches the start of a username or nickname."
                : ListText.Build("members", found.Count, found, static (sb, u) => Summarize(sb, u));
        }

        var page = await DiscordErrors.RunAsync(async () => await rest.GetGuildUsersAsync(
            guild, new PaginationProperties<ulong> { From = after_, Direction = after_ is null ? null : PaginationDirection.After, BatchSize = Math.Min(limit, 1000) }).Take(limit).ToListAsync(cancellationToken));
        return page.Count == 0
            ? "No members found."
            : ListText.Build("members", page.Count, page, static (sb, u) => Summarize(sb, u));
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
        var user = SnowflakeParser.Require(userId, nameof(userId));
        var nick = nickname is null ? null : (string.IsNullOrWhiteSpace(nickname) ? string.Empty : nickname.Trim());
        if (nick is { Length: > MaxNicknameLength })
        {
            throw new McpException($"nickname is {nick.Length} characters; Discord allows at most {MaxNicknameLength}.");
        }

        var add = RoleList(addRoleIds, nameof(addRoleIds), guild);
        var remove = RoleList(removeRoleIds, nameof(removeRoleIds), guild);
        if (add.Intersect(remove).Any())
        {
            throw new McpException("The same role cannot be in both addRoleIds and removeRoleIds.");
        }

        ToolArguments.OptionalRange(timeoutMinutes, 0, MaxTimeoutMinutes, nameof(timeoutMinutes));
        var disconnect = voiceChannelId is not null && string.IsNullOrWhiteSpace(voiceChannelId);
        var voice = voiceChannelId is null || disconnect ? (ulong?)null : SnowflakeParser.Require(voiceChannelId, nameof(voiceChannelId));
        if (nick is null && add.Count == 0 && remove.Count == 0 && timeoutMinutes is null && voiceChannelId is null && mute is null && deafen is null && bypassVerification is null)
        {
            throw new McpException("Nothing to change: give at least one of nickname, addRoleIds, removeRoleIds, timeoutMinutes, voiceChannelId, mute, deafen or bypassVerification.");
        }

        var changes = new List<string>();
        var member = await DiscordErrors.RunAsync(async () =>
        {
            var target = await rest.GetGuildUserAsync(guild, user, cancellationToken: cancellationToken);
            Dictionary<ulong, string> roleNames = [];
            if (add.Count > 0 || remove.Count > 0)
            {
                foreach (var role in await rest.GetGuildRolesAsync(guild, cancellationToken: cancellationToken))
                {
                    roleNames[role.Id] = role.Name;
                }

                foreach (var role in add.Concat(remove))
                {
                    if (!roleNames.ContainsKey(role))
                    {
                        throw new McpException($"Role {role} was not found in server {guild}.");
                    }
                }
            }

            if (voice is { } channel && await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken) is not IVoiceGuildChannel)
            {
                throw new McpException($"Channel {channel} is not a voice or stage channel.");
            }

            var audit = ToolArguments.Reason(reason);
            JsonObject body = [];
            if (nick is not null)
            {
                var value = nick.Length == 0 ? null : nick;
                if (await bot.IdAsync(cancellationToken) == user)
                {
                    await RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/members/@me", new JsonObject { ["nick"] = value }, audit, cancellationToken);
                }
                else
                {
                    body["nick"] = value;
                }

                changes.Add(value is null ? "nickname reset" : $"nickname set to '{value}'");
            }

            if (timeoutMinutes is { } minutes)
            {
                var until = DateTimeOffset.UtcNow.AddMinutes(minutes);
                body["communication_disabled_until"] = minutes == 0 ? null : until.ToString("O", CultureInfo.InvariantCulture);
                changes.Add(minutes == 0 ? "timeout removed" : $"timed out until {until:u}");
            }

            if (voiceChannelId is not null)
            {
                body["channel_id"] = voice?.ToString(CultureInfo.InvariantCulture);
                changes.Add(voice is null ? "disconnected from voice" : $"moved to voice channel {voice}");
            }

            if (mute is { } muted)
            {
                body["mute"] = muted;
                changes.Add(muted ? "server-muted" : "server-unmuted");
            }

            if (deafen is { } deafened)
            {
                body["deaf"] = deafened;
                changes.Add(deafened ? "server-deafened" : "server-undeafened");
            }

            if (bypassVerification is { } bypass)
            {
                // Discord replaces the member's flags as a whole, so the ones they have now are carried over.
                var flags = bypass ? target.GuildFlags | GuildUserFlags.BypassesVerification : target.GuildFlags & ~GuildUserFlags.BypassesVerification;
                body["flags"] = (int)flags;
                changes.Add(bypass ? "set to bypass verification" : "no longer bypasses verification");
            }

            if (body.Count > 0)
            {
                await RawRest.PatchMemberAsync(rest, guild, user, body, audit, cancellationToken);
            }

            foreach (var role in add)
            {
                await rest.AddGuildUserRoleAsync(guild, user, role, audit, cancellationToken);
            }

            if (add.Count > 0)
            {
                changes.Add("gave roles " + string.Join(", ", add.Select(r => roleNames[r])));
            }

            foreach (var role in remove)
            {
                await rest.RemoveGuildUserRoleAsync(guild, user, role, audit, cancellationToken);
            }

            if (remove.Count > 0)
            {
                changes.Add("removed roles " + string.Join(", ", remove.Select(r => roleNames[r])));
            }

            return target;
        });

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
        var channel = SnowflakeParser.Require(channelId, nameof(channelId));
        var user = SnowflakeParser.Optional(userId, nameof(userId));

        await DiscordErrors.RunAsync(async () =>
        {
            if (await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken) is not StageGuildChannel)
            {
                throw new McpException($"Channel {channel} is not a stage channel.");
            }

            if (user is { } member)
            {
                await rest.ModifyGuildUserVoiceStateAsync(guild, channel, member, o => o.Suppress = suppress, cancellationToken: cancellationToken);
            }
            else
            {
                await rest.ModifyCurrentGuildUserVoiceStateAsync(guild, o => { o.ChannelId = channel; o.Suppress = suppress; }, cancellationToken: cancellationToken);
            }
        });

        return $"{(string.IsNullOrWhiteSpace(userId) ? "The bot" : $"User {userId.Trim()}")} is now {(suppress ? "in the audience" : "allowed to speak")} on stage channel {channelId.Trim()}.";
    }

    /// <summary>Describes one member, or a user who has left from their account, optionally with their voice state.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="user">ID of the user.</param>
    /// <param name="includeVoiceState">Whether to add the voice state.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    private async Task<string> DescribeOneAsync(ulong guild, ulong user, bool includeVoiceState, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        try
        {
            Describe(sb, await rest.GetGuildUserAsync(guild, user, cancellationToken: cancellationToken));
        }
        catch (RestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            var account = await rest.GetUserAsync(user, cancellationToken: cancellationToken);
            sb.Append(CultureInfo.InvariantCulture, $"Not a member of this server. Account: {account.Username} (ID: {account.Id}), global name: {account.GlobalName ?? "none"}{(account.IsBot ? ", bot" : string.Empty)}");
            return sb.ToString();
        }

        if (includeVoiceState)
        {
            try
            {
                var state = await rest.GetGuildUserVoiceStateAsync(guild, user, cancellationToken: cancellationToken);
                sb.Append(CultureInfo.InvariantCulture, $"\nVoice: channel {state.ChannelId?.ToString(CultureInfo.InvariantCulture) ?? "none"}, server-muted: {state.IsMuted}, server-deafened: {state.IsDeafened}, self-muted: {state.IsSelfMuted}, self-deafened: {state.IsSelfDeafened}, suppressed: {state.Suppressed}");
            }
            catch (RestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                sb.Append("\nVoice: not in a voice channel");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Discord has no "members of a role" call, so this scans the member list in order of ID and keeps those with the role. The scan is
    /// bounded (<see cref="MaxRoleScan"/> members per call, which the members route's limit of 10 requests per 10 seconds turns into
    /// about 20 seconds) and says where to continue. The documented per-role member counts end it early: a role nobody has needs no
    /// scan, and a scan from the start stops once every holder has been found.
    /// </summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="role">ID of the role.</param>
    /// <param name="limit">How many members to return at most.</param>
    /// <param name="after">Only members with an ID after this one, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model: the holders found, the role's total and where to continue.</returns>
    private async Task<string> ListRoleMembersAsync(ulong guild, ulong role, int limit, ulong? after, CancellationToken cancellationToken)
    {
        var name = (await rest.GetGuildRolesAsync(guild, cancellationToken: cancellationToken)).FirstOrDefault(r => r.Id == role)?.Name
            ?? throw new McpException($"Role {role} was not found in server {guild}.");
        var counts = await RawRest.GetAsync(rest, $"/guilds/{guild}/roles/member-counts", cancellationToken);
        var total = counts?[role.ToString(CultureInfo.InvariantCulture)]?.GetValue<int>() ?? 0;
        var label = $"{name} (ID: {role})";
        if (total == 0)
        {
            return $"No members have the role {label}.";
        }

        var found = new List<GuildUser>(Math.Min(limit, total));
        var scanned = 0;
        ulong last = after ?? 0;
        var more = false;
        var pages = rest.GetGuildUsersAsync(guild, new PaginationProperties<ulong> { From = after, Direction = after is null ? null : PaginationDirection.After, BatchSize = MaxMemberPage });
        await foreach (var member in pages.WithCancellation(cancellationToken))
        {
            scanned++;
            last = member.Id;
            if (scanned % MaxMemberPage == 0 && CallProgress.WantsReport(cancellationToken))
            {
                await CallProgress.ReportAsync(scanned, MaxRoleScan, $"Scanned {scanned} members, {found.Count} have the role so far", cancellationToken);
            }

            if (member.RoleIds.Contains(role))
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

            if (scanned >= MaxRoleScan)
            {
                break;
            }
        }

        var builder = new StringBuilder();
        if (found.Count == 0)
        {
            builder.Append(CultureInfo.InvariantCulture, $"None of the {scanned} members scanned{(after is null ? string.Empty : $" after {after}")} have the role {label}.");
        }
        else
        {
            builder.Append(ListText.Build($"members with the role {label}", found.Count, found, static (sb, u) => Summarize(sb, u)));
        }

        builder.Append(CultureInfo.InvariantCulture, $"\n{total} members have this role in total.");
        if (more)
        {
            builder.Append(CultureInfo.InvariantCulture, $"\nThere are more: call again with after={found[^1].Id}.");
        }
        else if (scanned >= MaxRoleScan)
        {
            builder.Append(CultureInfo.InvariantCulture, $"\nStopped after scanning {scanned} members (up to ID {last}), not the whole list: call again with after={last} to continue.");
        }

        return builder.ToString();
    }

    /// <summary>Finds members whose username or nickname starts with the text; text that is a member ID finds that member.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="text">The text to search for.</param>
    /// <param name="limit">How many members to return at most.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The members found.</returns>
    private async Task<IReadOnlyList<GuildUser>> SearchAsync(ulong guild, string text, int limit, CancellationToken cancellationToken)
    {
        if (SnowflakeParser.TryParse(text, out var id))
        {
            try
            {
                return [await rest.GetGuildUserAsync(guild, id, cancellationToken: cancellationToken)];
            }
            catch (RestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // Not a member ID after all; fall through to a name search.
            }
        }

        return await rest.FindGuildUserAsync(guild, text, Math.Min(limit, 1000), cancellationToken: cancellationToken);
    }

    /// <summary>Parses a comma-separated list of role IDs and refuses the <c>@everyone</c> role.</summary>
    /// <param name="csv">The comma-separated IDs, or null.</param>
    /// <param name="name">The tool parameter name for error messages.</param>
    /// <param name="guild">ID of the server.</param>
    /// <returns>The role IDs.</returns>
    private static List<ulong> RoleList(string? csv, string name, ulong guild)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var roles = SnowflakeParser.List(csv, name);
        return roles.Contains(guild)
            ? throw new McpException($"Cannot change the @everyone role with this tool. That is restricted because it applies to every member ({name}).")
            : roles;
    }

    /// <summary>Adds one list line for a member.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="member">The member.</param>
    private static void Summarize(StringBuilder sb, GuildUser member)
        => sb.Append("- ").Append(member.Username).Append(" (ID: ").Append(member.Id).Append(") global name: ").Append(member.GlobalName ?? "none")
            .Append(", nickname: ").Append(member.Nickname ?? "none").Append(member.IsBot ? ", bot" : string.Empty);

    /// <summary>Adds the detailed description of a member: names, joined date, timeout and role IDs.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="member">The member.</param>
    private static void Describe(StringBuilder sb, GuildUser member)
    {
        sb.Append(CultureInfo.InvariantCulture, $"Username: {member.Username}\nID: {member.Id}\nGlobal name: {member.GlobalName ?? "none"}\nNickname: {member.Nickname ?? "none"}\n");
        sb.Append(CultureInfo.InvariantCulture, $"Effective name: {member.Nickname ?? member.GlobalName ?? member.Username}\nBot: {(member.IsBot ? "yes" : "no")}\n");
        sb.Append(CultureInfo.InvariantCulture, $"Joined: {member.JoinedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "unknown"}\n");
        sb.Append(CultureInfo.InvariantCulture, $"Timed out until: {member.TimeOutUntil?.ToString("u", CultureInfo.InvariantCulture) ?? "no"}\n");
        sb.Append(CultureInfo.InvariantCulture, $"Member flags: {(member.GuildFlags == 0 ? "none" : member.GuildFlags.ToString())}\n");
        sb.Append(CultureInfo.InvariantCulture, $"Role IDs: {(member.RoleIds.Count == 0 ? "none" : string.Join(", ", member.RoleIds))}");
    }
}
