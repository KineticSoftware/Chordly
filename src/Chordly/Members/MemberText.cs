using System.Globalization;
using System.Text;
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
        => sb.Append("- ").Append(member.Username).Append(" (ID: ").Append(member.Id.Value).Append(") global name: ").Append(member.GlobalName ?? "none")
            .Append(", nickname: ").Append(member.Nickname ?? "none").Append(member.IsBot ? ", bot" : string.Empty);
}
