using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Members;

/// <summary>How bans and the results of banning are written for the model.</summary>
internal static class BanText
{
    /// <summary>Says whose messages a ban deleted, to follow "Banned ...".</summary>
    /// <param name="seconds">How far back messages were deleted; 0 for none.</param>
    /// <returns>The text, empty when nothing was deleted.</returns>
    public static string Deleted(int seconds)
        => seconds > 0 ? string.Create(CultureInfo.InvariantCulture, $" and deleted their messages from the last {seconds} seconds") : string.Empty;

    /// <summary>The answer to banning several users at once.</summary>
    /// <param name="banned">How many were banned.</param>
    /// <param name="asked">How many were asked for.</param>
    /// <param name="failed">The users who could not be banned.</param>
    /// <param name="deleted">What <see cref="Deleted"/> says.</param>
    /// <returns>The text.</returns>
    public static string Bulk(int banned, int asked, IReadOnlyList<ulong> failed, string deleted)
    {
        var sb = StringBuilders.Rent();
        sb.Append("Banned ").Append(banned).Append(" of ").Append(asked).Append(" users").Append(deleted).Append('.');
        if (failed.Count > 0)
        {
            sb.Append(" Could not ban: ");
            for (var i = 0; i < failed.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(failed[i]);
            }

            sb.Append(" (Discord gives no reason; there may be no such user, or they are above the bot in the role hierarchy).");
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The answer to whether one user is banned, when they are.</summary>
    /// <param name="ban">The ban.</param>
    /// <returns>The text.</returns>
    public static string One(GuildBan ban) => $"User {ban.User.Username} (ID: {ban.User.Id}) is banned. Reason: {ban.Reason ?? "none given"}";

    /// <summary>Lists bans, one line each.</summary>
    /// <param name="bans">The bans.</param>
    /// <returns>The text.</returns>
    public static string List(IReadOnlyList<GuildBan> bans)
        => bans.Count == 0
            ? "No banned users found."
            : ListText.Build("banned users", bans.Count, bans, static (sb, ban) => Line(sb, ban));

    /// <summary>Adds one list line for a ban.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="ban">The ban.</param>
    private static void Line(StringBuilder sb, GuildBan ban)
        => sb.Append("- ").Append(ban.User.Username).Append(" (ID: ").Append(ban.User.Id).Append(") | Reason: ").Append(ban.Reason ?? "none given");
}
