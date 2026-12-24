using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Invites;

/// <summary>How invites are written for the model.</summary>
internal static class InviteText
{
    /// <summary>The most users of a restricted invite that are listed.</summary>
    public const int MaxListedTargets = 50;

    /// <summary>The answer after an invite was created: its link and what it was created with.</summary>
    /// <param name="code">The invite code.</param>
    /// <param name="maxAge">Seconds it lasts; 0 for ever.</param>
    /// <param name="maxUses">How often it can be used; 0 for no limit.</param>
    /// <param name="temporary">Whether membership through it is temporary.</param>
    /// <param name="targets">The only users who can use it; empty for everyone.</param>
    /// <param name="roles">Roles it gives.</param>
    /// <returns>The text.</returns>
    public static string Created(string code, int maxAge, int maxUses, bool temporary, List<ulong> targets, ulong[] roles)
    {
        var sb = StringBuilders.Rent();
        sb.Append("Created invite: https://discord.gg/").Append(code).Append("\n  • Max Age: ");
        if (maxAge == 0)
        {
            sb.Append("Never expires");
        }
        else
        {
            sb.Append(maxAge).Append('s');
        }

        sb.Append("\n  • Max Uses: ");
        if (maxUses == 0)
        {
            sb.Append("Unlimited");
        }
        else
        {
            sb.Append(maxUses);
        }

        sb.Append("\n  • Temporary membership: ").Append(temporary);
        for (var i = 0; i < targets.Count; i++)
        {
            sb.Append(i == 0 ? "\n  • Only usable by: " : ", ").Append(targets[i]);
        }

        for (var i = 0; i < roles.Length; i++)
        {
            sb.Append(i == 0 ? "\n  • Gives roles: " : ", ").Append(roles[i]);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Lists invites, one line each, or says there are none.</summary>
    /// <param name="invites">The invites.</param>
    /// <returns>The text.</returns>
    public static string List(IReadOnlyList<RestInvite> invites)
        => invites.Count == 0
            ? "No active invites found on this server."
            : ListText.Build("active invites", invites.Count, invites, AppendLine);

    /// <summary>Everything known about one invite.</summary>
    /// <param name="invite">The invite.</param>
    /// <param name="targets">Who it is restricted to, or null to leave that out.</param>
    /// <returns>The text.</returns>
    public static string Details(RestInvite invite, string? targets)
    {
        var sb = StringBuilders.Rent();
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

        sb.Append("Expires: ");
        if (invite.ExpiresAt is { } at)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{at:u}");
        }
        else
        {
            sb.Append("never");
        }

        if (targets is not null)
        {
            sb.Append("\nOnly usable by: ").Append(targets);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Who an invite is restricted to and how the last change to that list went.</summary>
    /// <param name="users">The users, at most one more than are listed.</param>
    /// <param name="job">The state of the last change, or null when the list has no job.</param>
    /// <returns>The text.</returns>
    public static string Targets(List<ulong> users, InviteTargetUsersJobStatus? job)
    {
        var sb = StringBuilders.Rent();
        if (users.Count == 0)
        {
            sb.Append("everyone (no restriction)");
        }

        for (var i = 0; i < users.Count && i < MaxListedTargets; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(users[i]);
        }

        if (users.Count > MaxListedTargets)
        {
            sb.Append(" and more (first ").Append(MaxListedTargets).Append(" shown)");
        }

        if (job is not null)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nLast change to the list: {job.Status} ({job.ProcessedUsers} of {job.TotalUsers} users)");
            if (job.ErrorMessage is { Length: > 0 } error)
            {
                sb.Append(", error: ").Append(error);
            }
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The answer after who an invite is for was changed.</summary>
    /// <param name="code">The invite code.</param>
    /// <param name="added">How many users were added.</param>
    /// <param name="removed">How many users were removed.</param>
    /// <param name="replaced">How many users the new list has; 0 when the list was not replaced.</param>
    /// <returns>The text.</returns>
    public static string Retargeted(string code, int added, int removed, int replaced)
        => replaced > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Invite {code} is now restricted to {replaced} users.")
            : string.Create(CultureInfo.InvariantCulture, $"Invite {code}: added {added} and removed {removed} users. Large lists finish in the background (see get_invites with withTargetUsers).");

    /// <summary>One list line for an invite: link, channel, creator, uses and expiry.</summary>
    /// <param name="sb">The builder the line is added to.</param>
    /// <param name="invite">The invite.</param>
    private static void AppendLine(StringBuilder sb, RestInvite invite)
    {
        sb.Append("- https://discord.gg/").Append(invite.Code);
        if (invite.Channel is IGuildChannel channel)
        {
            sb.Append(" | Channel: ").Append(channel.Name);
        }

        if (invite.Inviter is { } inviter)
        {
            sb.Append(" | By: ").Append(inviter.Username);
        }

        sb.Append(" | Uses: ");
        if (invite.Uses is { } uses)
        {
            sb.Append(uses);
        }
        else
        {
            sb.Append('?');
        }

        sb.Append(" | Max Uses: ");
        if (invite.MaxUses is { } maxUses and not 0)
        {
            sb.Append(maxUses);
        }
        else
        {
            sb.Append("Unlimited");
        }

        sb.Append(" | Max Age: ");
        if (invite.MaxAge is { } maxAge and not 0)
        {
            sb.Append(maxAge).Append('s');
        }
        else
        {
            sb.Append("Never");
        }
    }
}
