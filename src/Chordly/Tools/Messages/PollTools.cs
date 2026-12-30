using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using ModelContextProtocol.Server;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Messages;

/// <summary>Reading the voters of a poll and ending one early.</summary>
[McpServerToolType]
[ToolGroup("Messages")]
public sealed class PollTools(RestClient rest)
{
    /// <summary>
    /// List who voted for one answer of a poll. Answer IDs start at 1 in the order the answers were given
    /// </summary>
    /// <param name="channelId">Discord channel ID</param>
    /// <param name="messageId">ID of the message that holds the poll</param>
    /// <param name="answerId">Answer number (1 to 10)</param>
    /// <param name="count">Maximum voters to return (1-100, default 50)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_poll_voters", Title = "Get poll voters", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory)]
    [Description("List who voted for one answer of a poll. Answer IDs start at 1 in the order the answers were given")]
    public async Task<string> GetPollVoters(
        [Description("Discord channel ID")] string channelId,
        [Description("ID of the message that holds the poll")] string messageId,
        [Description("Answer number (1 to 10)")] int answerId,
        [Description("Maximum voters to return (1-100, default 50)")] int count = 50,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var message = MessageId.Require(messageId, nameof(messageId));
        ToolArguments.Range(answerId, 1, 10, nameof(answerId));
        ToolArguments.Range(count, 1, 100, nameof(count));

        var users = await DiscordErrors.RunAsync(async () => await rest.GetMessagePollAnswerVotersAsync(channel.Value, message.Value, answerId).Take(count).ToListAsync(cancellationToken));
        return users.Count == 0
            ? "Nobody voted for that answer."
            : ListText.Build($"voters for answer {answerId.ToString(CultureInfo.InvariantCulture)}", users.Count, users, static (sb, u) => sb.Append("- ").Append(u.Username).Append(" (ID: ").Append(u.Id).Append(')'));
    }

    /// <summary>
    /// End a poll now so no more votes are counted. Only polls the bot posted can be ended
    /// </summary>
    /// <param name="channelId">Discord channel ID</param>
    /// <param name="messageId">ID of the message that holds the poll</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "end_poll", Title = "End poll", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.ViewChannel | Permissions.ReadMessageHistory, When = "Discord only lets the bot end polls it posted itself")]
    [Description("End a poll now so no more votes are counted. Only polls the bot posted can be ended")]
    public async Task<string> EndPoll(
        [Description("Discord channel ID")] string channelId,
        [Description("ID of the message that holds the poll")] string messageId,
        CancellationToken cancellationToken = default)
    {
        var channel = ChannelId.Require(channelId, nameof(channelId));
        var message = MessageId.Require(messageId, nameof(messageId));

        await DiscordErrors.RunAsync(() => rest.EndMessagePollAsync(channel.Value, message.Value, cancellationToken: cancellationToken));
        return "Poll ended.";
    }
}
