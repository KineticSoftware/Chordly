using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Identity;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Members;

/// <summary>The changes one <c>edit_member</c> call asks for. <see cref="Read"/> checks them; <see cref="SendAsync"/> makes them.</summary>
internal sealed record MemberEdit
{
    private const int MaxNicknameLength = 32;
    private const int MaxTimeoutMinutes = 40320;

    /// <summary>The new nickname, empty to reset it, or null to leave it.</summary>
    public string? Nickname { get; private init; }

    /// <summary>Roles to give.</summary>
    public required List<ulong> AddRoles { get; init; }

    /// <summary>Roles to take away.</summary>
    public required List<ulong> RemoveRoles { get; init; }

    /// <summary>How long to time the member out, 0 to end a timeout, or null to leave it.</summary>
    public int? TimeoutMinutes { get; private init; }

    /// <summary>Whether the member is to be moved to another voice channel or disconnected.</summary>
    public bool Moves { get; private init; }

    /// <summary>The channel to move the member to; null with <see cref="Moves"/> disconnects them.</summary>
    public ChannelId? VoiceChannel { get; private init; }

    /// <summary>Server-mute or unmute, or null to leave it.</summary>
    public bool? Mute { get; private init; }

    /// <summary>Server-deafen or undeafen, or null to leave it.</summary>
    public bool? Deafen { get; private init; }

    /// <summary>Let the member past verification or take that away, or null to leave it.</summary>
    public bool? BypassVerification { get; private init; }

    /// <summary>Checks the arguments of an edit, in the order the tool lists them.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="nickname">The new nickname, or null.</param>
    /// <param name="addRoleIds">Comma-separated role IDs to give, or null.</param>
    /// <param name="removeRoleIds">Comma-separated role IDs to take away, or null.</param>
    /// <param name="timeoutMinutes">The timeout in minutes, or null.</param>
    /// <param name="voiceChannelId">The channel to move to, empty to disconnect, or null.</param>
    /// <param name="mute">Server-mute, or null.</param>
    /// <param name="deafen">Server-deafen, or null.</param>
    /// <param name="bypassVerification">Bypass verification, or null.</param>
    /// <returns>The edit.</returns>
    public static MemberEdit Read(
        GuildId guild, string? nickname, string? addRoleIds, string? removeRoleIds, int? timeoutMinutes, string? voiceChannelId, bool? mute, bool? deafen, bool? bypassVerification)
    {
        var nick = nickname is null ? null : (string.IsNullOrWhiteSpace(nickname) ? string.Empty : nickname.Trim());
        if (nick is { Length: > MaxNicknameLength })
        {
            throw new McpException($"nickname is {nick.Length} characters; Discord allows at most {MaxNicknameLength}.");
        }

        var add = RoleList(addRoleIds, nameof(addRoleIds), guild);
        var remove = RoleList(removeRoleIds, nameof(removeRoleIds), guild);
        foreach (var role in add)
        {
            if (remove.Contains(role))
            {
                throw new McpException("The same role cannot be in both addRoleIds and removeRoleIds.");
            }
        }

        ToolArguments.OptionalRange(timeoutMinutes, 0, MaxTimeoutMinutes, nameof(timeoutMinutes));
        var channel = string.IsNullOrWhiteSpace(voiceChannelId) ? (ChannelId?)null : ChannelId.Require(voiceChannelId, nameof(voiceChannelId));
        if (nick is null && add.Count == 0 && remove.Count == 0 && timeoutMinutes is null && voiceChannelId is null && mute is null && deafen is null && bypassVerification is null)
        {
            throw new McpException("Nothing to change: give at least one of nickname, addRoleIds, removeRoleIds, timeoutMinutes, voiceChannelId, mute, deafen or bypassVerification.");
        }

        return new()
        {
            Nickname = nick,
            AddRoles = add,
            RemoveRoles = remove,
            TimeoutMinutes = timeoutMinutes,
            Moves = voiceChannelId is not null,
            VoiceChannel = channel,
            Mute = mute,
            Deafen = deafen,
            BypassVerification = bypassVerification,
        };
    }

    /// <summary>
    /// Makes the changes. The roles and the voice channel are checked first, so nothing is changed when one of them is wrong. The
    /// bot's own nickname goes through its own route; the other fields go in one request, and each role in its own.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="bot">The bot's own account.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="user">ID of the member.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The member as they were before, and what was changed, in words.</returns>
    public async Task<(GuildUser Member, IReadOnlyList<string> Changes)> SendAsync(
        RestClient rest, BotUser bot, GuildId guild, UserId user, string? reason, CancellationToken cancellationToken)
    {
        var target = await rest.GetGuildUserAsync(guild.Value, user.Value, cancellationToken: cancellationToken);
        var roleNames = await RoleNamesAsync(rest, guild, cancellationToken);
        if (VoiceChannel is { } channel && await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken) is not IVoiceGuildChannel)
        {
            throw new McpException($"Channel {channel} is not a voice or stage channel.");
        }

        var audit = ToolArguments.Reason(reason);
        JsonObject body = [];
        List<string> changes = [];
        if (Nickname is not null)
        {
            var value = Nickname.Length == 0 ? null : Nickname;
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

        Fill(body, changes, target.GuildFlags, DateTimeOffset.UtcNow);
        if (body.Count > 0)
        {
            await RawRest.PatchMemberAsync(rest, guild, user, body, audit, cancellationToken);
        }

        foreach (var role in AddRoles)
        {
            await rest.AddGuildUserRoleAsync(guild.Value, user.Value, role, audit, cancellationToken);
        }

        if (AddRoles.Count > 0)
        {
            changes.Add("gave roles " + Names(AddRoles, roleNames));
        }

        foreach (var role in RemoveRoles)
        {
            await rest.RemoveGuildUserRoleAsync(guild.Value, user.Value, role, audit, cancellationToken);
        }

        if (RemoveRoles.Count > 0)
        {
            changes.Add("removed roles " + Names(RemoveRoles, roleNames));
        }

        return (target, changes);
    }

    /// <summary>Adds the fields that share one request, apart from the nickname.</summary>
    /// <param name="body">The request body.</param>
    /// <param name="changes">What is changed, in words.</param>
    /// <param name="flags">The member's flags as they are now.</param>
    /// <param name="now">The time a timeout counts from.</param>
    internal void Fill(JsonObject body, List<string> changes, GuildUserFlags flags, DateTimeOffset now)
    {
        if (TimeoutMinutes is { } minutes)
        {
            var until = now.AddMinutes(minutes);
            body["communication_disabled_until"] = minutes == 0 ? null : until.ToString("O", CultureInfo.InvariantCulture);
            changes.Add(minutes == 0 ? "timeout removed" : $"timed out until {until:u}");
        }

        if (Moves)
        {
            body["channel_id"] = VoiceChannel?.ToString(CultureInfo.InvariantCulture);
            changes.Add(VoiceChannel is null ? "disconnected from voice" : $"moved to voice channel {VoiceChannel}");
        }

        if (Mute is { } muted)
        {
            body["mute"] = muted;
            changes.Add(muted ? "server-muted" : "server-unmuted");
        }

        if (Deafen is { } deafened)
        {
            body["deaf"] = deafened;
            changes.Add(deafened ? "server-deafened" : "server-undeafened");
        }

        if (BypassVerification is { } bypass)
        {
            // Discord replaces the member's flags as a whole, so the ones they have now are carried over.
            body["flags"] = (int)(bypass ? flags | GuildUserFlags.BypassesVerification : flags & ~GuildUserFlags.BypassesVerification);
            changes.Add(bypass ? "set to bypass verification" : "no longer bypasses verification");
        }
    }

    /// <summary>Parses a comma-separated list of role IDs and refuses the <c>@everyone</c> role.</summary>
    /// <param name="csv">The comma-separated IDs, or null.</param>
    /// <param name="name">The tool parameter name for error messages.</param>
    /// <param name="guild">ID of the server.</param>
    /// <returns>The role IDs.</returns>
    private static List<ulong> RoleList(string? csv, string name, GuildId guild)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var roles = SnowflakeParser.List(csv, name);
        return roles.Contains(guild.Value)
            ? throw new McpException($"Cannot change the @everyone role with this tool. That is restricted because it applies to every member ({name}).")
            : roles;
    }

    /// <summary>The names of the given roles, separated by commas.</summary>
    /// <param name="roles">The role IDs.</param>
    /// <param name="names">The server's role names by ID.</param>
    /// <returns>The names.</returns>
    private static string Names(List<ulong> roles, Dictionary<ulong, string> names)
    {
        var sb = StringBuilders.Rent();
        for (var i = 0; i < roles.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(names[roles[i]]);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The server's role names by ID, when roles are to be changed, after checking that each of them exists.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The names; empty, without asking Discord, when no role is to be changed.</returns>
    private async Task<Dictionary<ulong, string>> RoleNamesAsync(RestClient rest, GuildId guild, CancellationToken cancellationToken)
    {
        Dictionary<ulong, string> names = [];
        if (AddRoles.Count == 0 && RemoveRoles.Count == 0)
        {
            return names;
        }

        foreach (var role in await rest.GetGuildRolesAsync(guild.Value, cancellationToken: cancellationToken))
        {
            names[role.Id] = role.Name;
        }

        Require(AddRoles);
        Require(RemoveRoles);
        return names;

        void Require(List<ulong> roles)
        {
            foreach (var role in roles)
            {
                if (!names.ContainsKey(role))
                {
                    throw new McpException($"Role {role} was not found in server {guild}.");
                }
            }
        }
    }
}
