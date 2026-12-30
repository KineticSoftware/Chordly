using System.Globalization;
using System.Buffers;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord;
using NetCord.Gateway;
using NetCord.Rest;

namespace Chordly.Members;

/// <summary>How members, accounts and voice states are written for the model.</summary>
internal static class MemberText
{
    /// <summary>Lists members, one line each.</summary>
    /// <param name="header">What the lines are, for the first line.</param>
    /// <param name="members">The members.</param>
    /// <returns>The text.</returns>
    public static string List(string header, IReadOnlyList<GuildUser> members)
        => ListText.Build(header, members.Count, members, static (sb, member) => Summarize(sb, member));

    /// <summary>Lists a page of members, one line each, from Discord's JSON: no objects and no strings are made of the members.</summary>
    /// <param name="header">What the lines are, for the first line.</param>
    /// <param name="members">The page as Discord sent it.</param>
    /// <returns>The text.</returns>
    public static string List(string header, JsonElement members)
    {
        var sb = StringBuilders.Rent();
        sb.Append("Retrieved ").Append(members.GetArrayLength()).Append(' ').Append(header).Append(":\n");
        var first = true;
        foreach (var member in members.EnumerateArray())
        {
            if (!first)
            {
                sb.Append('\n');
            }

            first = false;
            Summarize(sb, member);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Adds a list of members, one line each, to a builder.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="header">What the lines are, for the first line.</param>
    /// <param name="members">What to show of each member.</param>
    public static void AppendList(StringBuilder sb, string header, IReadOnlyList<MemberSummary> members)
        => ListText.Append(sb, header, members.Count, members, static (builder, member) => Summarize(builder, member));

    /// <summary>Adds the detailed description of a member: names, joined date, timeout and role IDs.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="member">The member.</param>
    public static void Describe(StringBuilder sb, GuildUser member)
    {
        sb.Append(CultureInfo.InvariantCulture, $"Username: {member.Username}\nID: {member.Id}\nGlobal name: {member.GlobalName ?? "none"}\nNickname: {member.Nickname ?? "none"}\n");
        sb.Append(CultureInfo.InvariantCulture, $"Effective name: {member.Nickname ?? member.GlobalName ?? member.Username}\nBot: {(member.IsBot ? "yes" : "no")}\n");
        sb.Append("Joined: ");
        if (member.JoinedAt is { } joined)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{joined:yyyy-MM-dd}");
        }
        else
        {
            sb.Append("unknown");
        }

        sb.Append("\nTimed out until: ");
        if (member.TimeOutUntil is { } until)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{until:u}");
        }
        else
        {
            sb.Append("no");
        }

        sb.Append('\n');
        sb.Append(CultureInfo.InvariantCulture, $"Member flags: {(member.GuildFlags == 0 ? "none" : member.GuildFlags.ToString())}\n");
        sb.Append("Role IDs: ");
        if (member.RoleIds.Count == 0)
        {
            sb.Append("none");
            return;
        }

        for (var i = 0; i < member.RoleIds.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(member.RoleIds[i]);
        }
    }

    /// <summary>Adds the description of a user who is not a member, from their account.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="account">The user's account.</param>
    public static void DescribeAccount(StringBuilder sb, User account)
        => sb.Append(CultureInfo.InvariantCulture, $"Not a member of this server. Account: {account.Username} (ID: {account.Id}), global name: {account.GlobalName ?? "none"}{(account.IsBot ? ", bot" : string.Empty)}");

    /// <summary>Adds a member's voice state on a line of its own.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="state">The voice state, or null when the member is not in voice.</param>
    public static void DescribeVoice(StringBuilder sb, VoiceState? state)
    {
        if (state is null)
        {
            sb.Append("\nVoice: not in a voice channel");
            return;
        }

        sb.Append("\nVoice: channel ");
        if (state.ChannelId is { } channel)
        {
            sb.Append(channel);
        }
        else
        {
            sb.Append("none");
        }

        sb.Append(CultureInfo.InvariantCulture, $", server-muted: {state.IsMuted}, server-deafened: {state.IsDeafened}, self-muted: {state.IsSelfMuted}, self-deafened: {state.IsSelfDeafened}, suppressed: {state.Suppressed}");
    }

    /// <summary>Adds one list line for a member.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="member">The member.</param>
    private static void Summarize(StringBuilder sb, GuildUser member)
        => Summarize(sb, new MemberSummary(new(member.Id), member.Username, member.GlobalName, member.Nickname, member.IsBot));

    /// <summary>Adds one list line for a member.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="member">What to show of the member.</param>
    private static void Summarize(StringBuilder sb, MemberSummary member)
        => AppendLine(sb, member.Id.Value, member.Username, member.GlobalName ?? "none", member.Nickname ?? "none", member.IsBot);

    /// <summary>Adds one list line for a member as Discord sent it.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="member">The member.</param>
    private static void Summarize(StringBuilder sb, JsonElement member)
    {
        var user = member.GetProperty("user"u8);
        var username = user.GetProperty("username"u8);
        var globalName = user.Field("global_name"u8);
        var nickname = member.Field("nick"u8);

        // One rented buffer holds all three names at once, each after the one before.
        var usernameRoom = username.MaxTextLength();
        var globalRoom = globalName.HasValue() ? globalName.MaxTextLength() : 0;
        var buffer = ArrayPool<char>.Shared.Rent(usernameRoom + globalRoom + (nickname.HasValue() ? nickname.MaxTextLength() : 0));
        try
        {
            AppendLine(
                sb,
                user.GetProperty("id"u8).GetId(),
                TextIn(username, buffer),
                TextIn(globalName, buffer.AsSpan(usernameRoom)),
                TextIn(nickname, buffer.AsSpan(usernameRoom + globalRoom)),
                user.Field("bot"u8).ValueKind == JsonValueKind.True);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    /// <summary>A name's text, written into a buffer.</summary>
    /// <param name="name">The name, or a missing field or <c>null</c>.</param>
    /// <param name="buffer">Room for the name.</param>
    /// <returns>The text, or "none" when there is no name.</returns>
    private static ReadOnlySpan<char> TextIn(JsonElement name, Span<char> buffer)
        => name.TryGetText(buffer, out var text) ? text : "none";

    /// <summary>The one format of a member's list line.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="id">ID of the member.</param>
    /// <param name="username">The account's username.</param>
    /// <param name="globalName">The account's display name, or "none".</param>
    /// <param name="nickname">The name in this server, or "none".</param>
    /// <param name="bot">Whether the account is a bot.</param>
    private static void AppendLine(StringBuilder sb, ulong id, ReadOnlySpan<char> username, ReadOnlySpan<char> globalName, ReadOnlySpan<char> nickname, bool bot)
        => sb.Append("- ").Append(username).Append(" (ID: ").Append(id).Append(") global name: ").Append(globalName)
            .Append(", nickname: ").Append(nickname).Append(bot ? ", bot" : string.Empty);
}
