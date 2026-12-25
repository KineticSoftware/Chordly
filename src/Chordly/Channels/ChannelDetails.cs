using System.Globalization;
using System.Text;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>What <c>get_channel</c> shows: the channel itself, then what has to be looked up about it.</summary>
internal static class ChannelDetails
{
    private const int MaxThreadMembersShown = 50;

    /// <summary>Reads one channel with its forum tags, permission overwrites, live stage and thread members.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">The server the channel must belong to.</param>
    /// <param name="channelId">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text.</returns>
    public static async Task<string> ReadAsync(RestClient rest, GuildId guildId, ChannelId channelId, CancellationToken cancellationToken)
    {
        var channel = await ChannelDescriptions.GetInGuildAsync(rest, guildId, channelId, cancellationToken);
        var sb = new StringBuilder();
        sb.Append(ChannelDescriptions.Info(channel));

        if (channel is ForumGuildChannel forum)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nTags ({forum.AvailableTags.Count}):\n{ChannelDescriptions.TagLines(forum)}");
        }

        if (channel.PermissionOverwrites.Count > 0)
        {
            var names = channel.PermissionOverwrites.Values.Any(o => o.Type == PermissionOverwriteType.Role)
                ? (await rest.GetGuildRolesAsync(guildId.Value, cancellationToken: cancellationToken)).ToDictionary(r => r.Id, r => r.Name)
                : [];
            sb.Append(CultureInfo.InvariantCulture, $"\nPermission overwrites ({channel.PermissionOverwrites.Count}):\n");
            OverwriteText.Append(sb, channel.PermissionOverwrites.Values, names);
        }

        if (channel is StageGuildChannel)
        {
            if (await ChannelOps.FindStageAsync(rest, channelId, cancellationToken) is { } stage)
            {
                sb.Append(CultureInfo.InvariantCulture, $"\nLive stage: {stage.Topic} ({stage.PrivacyLevel})");
            }
            else
            {
                sb.Append("\nNo live stage.");
            }
        }

        if (channel is GuildThread)
        {
            await AppendThreadMembersAsync(sb, rest, channelId, cancellationToken);
        }

        return sb.ToString();
    }

    /// <summary>Adds the first members of a thread.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="threadId">ID of the thread.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    private static async Task AppendThreadMembersAsync(StringBuilder sb, RestClient rest, ChannelId threadId, CancellationToken cancellationToken)
    {
        try
        {
            var members = await rest.GetGuildThreadUsersAsync(threadId.Value).Take(MaxThreadMembersShown).ToListAsync(cancellationToken);
            sb.Append(CultureInfo.InvariantCulture, $"\nThread members ({members.Count}{(members.Count == MaxThreadMembersShown ? "+" : string.Empty)}): ");
            for (var i = 0; i < members.Count; i++)
            {
                sb.Append(i == 0 ? string.Empty : ", ").Append(CultureInfo.InvariantCulture, $"{members[i].Id}");
            }
        }
        catch (RestException)
        {
            sb.Append("\n(Thread members could not be listed.)");
        }
    }
}
