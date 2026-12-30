using System.Globalization;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>What <c>get_channel</c> shows: the channel itself, then what has to be looked up about it.</summary>
internal static class ChannelDetails
{
    private const int MaxThreadMembersShown = 50;

    /// <summary>Reads one channel with its forum tags, permission overwrites, live stage and thread members.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="reads">Reads Discord.</param>
    /// <param name="guildId">The server the channel must belong to.</param>
    /// <param name="channelId">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    public static async Task<string> ReadAsync(RestClient rest, IDiscordReads reads, GuildId guildId, ChannelId channelId, CancellationToken cancellationToken)
    {
        // Everything is fetched before the text is built: the shared builder must not be held across an await.
        var channel = await ChannelDescriptions.GetInGuildAsync(rest, guildId, channelId, cancellationToken);
        using var roles = HasRoleOverwrite(channel) ? await reads.RolesAsync(guildId, cancellationToken) : null;
        var stage = channel is StageGuildChannel ? await ChannelOps.FindStageAsync(rest, channelId, cancellationToken) : null;
        var (members, refused) = channel is GuildThread ? await FindThreadMembersAsync(rest, channelId, cancellationToken) : default;
        return Text(channel, roles?.Root ?? default, stage, members, refused);
    }

    /// <summary>Builds the text from what was fetched.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="roles">Discord's list of the server's roles, or nothing when no role has an overwrite.</param>
    /// <param name="stage">The live stage of a stage channel, or null when none is live.</param>
    /// <param name="members">The first members of a thread, or null when they could not be listed.</param>
    /// <param name="membersRefused">Whether Discord refused to list them.</param>
    /// <returns>The text.</returns>
    internal static string Text(IGuildChannel channel, JsonElement roles, StageInstance? stage, List<ThreadUser>? members, bool membersRefused = false)
    {
        var sb = StringBuilders.Rent();
        ChannelDescriptions.AppendInfo(sb, channel);

        if (channel is ForumGuildChannel forum)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nTags ({forum.AvailableTags.Count}):\n");
            ChannelDescriptions.AppendTagLines(sb, forum);
        }

        if (channel.PermissionOverwrites.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nPermission overwrites ({channel.PermissionOverwrites.Count}):\n");
            OverwriteText.Append(sb, channel.PermissionOverwrites.Values, roles);
        }

        if (channel is StageGuildChannel)
        {
            if (stage is null)
            {
                sb.Append("\nNo live stage.");
            }
            else
            {
                sb.Append(CultureInfo.InvariantCulture, $"\nLive stage: {stage.Topic} ({stage.PrivacyLevel})");
            }
        }

        if (channel is GuildThread)
        {
            AppendThreadMembers(sb, members, membersRefused);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Whether any overwrite of the channel is for a role, so that the roles' names are needed.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True when one is.</returns>
    private static bool HasRoleOverwrite(IGuildChannel channel)
    {
        foreach (var overwrite in channel.PermissionOverwrites.Values)
        {
            if (overwrite.Type == PermissionOverwriteType.Role)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Fetches the first members of a thread.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="threadId">ID of the thread.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The members, or null when they could not be listed, and whether that is because Discord refused access.</returns>
    private static async Task<(List<ThreadUser>? Members, bool Refused)> FindThreadMembersAsync(RestClient rest, ChannelId threadId, CancellationToken cancellationToken)
    {
        try
        {
            return (await rest.GetGuildThreadUsersAsync(threadId.Value).Take(MaxThreadMembersShown).ToListAsync(cancellationToken), false);
        }
        catch (RestException ex)
        {
            // 50001 is how Discord refuses a member list to a bot without the intent; other failures say nothing about it.
            return (null, ex.Error?.Code == 50001);
        }
    }

    /// <summary>Adds the first members of a thread.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="members">The members, or null when they could not be listed.</param>
    /// <param name="refused">Whether Discord refused to list them.</param>
    private static void AppendThreadMembers(StringBuilder sb, List<ThreadUser>? members, bool refused)
    {
        if (members is null)
        {
            sb.Append("\n(Thread members could not be listed.").Append(refused ? " Listing them needs the Server Members intent.)" : ")");
            return;
        }

        sb.Append(CultureInfo.InvariantCulture, $"\nThread members ({members.Count}{(members.Count == MaxThreadMembersShown ? "+" : string.Empty)}): ");
        for (var i = 0; i < members.Count; i++)
        {
            sb.Append(i == 0 ? string.Empty : ", ").Append(members[i].Id);
        }
    }
}
