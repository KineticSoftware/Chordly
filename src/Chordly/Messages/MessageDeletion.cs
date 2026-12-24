using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>Deleting one message, and reading the list of a bulk delete.</summary>
internal static class MessageDeletion
{
    private const int MinBulk = 2;
    private const int MaxBulk = 100;

    /// <summary>Deletes one message, through the webhook when the destination is one.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">Where the message is.</param>
    /// <param name="message">ID of the message.</param>
    /// <param name="thread">The thread a webhook message is in, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when Discord has answered.</returns>
    public static async Task DeleteAsync(RestClient rest, MessageRoute route, MessageId message, ChannelId? thread, CancellationToken cancellationToken)
    {
        if (route.Webhook is { } hook)
        {
            await rest.DeleteWebhookMessageAsync(hook.Id.Value, hook.Token, message.Value, thread?.Value, cancellationToken: cancellationToken);
            return;
        }

        await rest.DeleteMessageAsync((await route.ChannelAsync(rest, cancellationToken)).Value, message.Value, cancellationToken: cancellationToken);
    }

    /// <summary>Reads the IDs of a bulk delete, each kept once. A webhook has no bulk delete.</summary>
    /// <param name="route">Where the messages are.</param>
    /// <param name="messageIds">The IDs given.</param>
    /// <returns>The distinct IDs, in the order given.</returns>
    public static List<ulong> BulkIds(MessageRoute route, IReadOnlyList<string>? messageIds)
    {
        if (route.Webhook is not null)
        {
            throw new McpException("A webhook's messages are deleted one at a time: use messageId.");
        }

        if (messageIds is not { Count: >= MinBulk and <= MaxBulk })
        {
            throw new McpException($"messageIds needs {MinBulk} to {MaxBulk} IDs; use messageId for a single message.");
        }

        var ids = new List<ulong>(messageIds.Count);
        for (var position = 0; position < messageIds.Count; position++)
        {
            var raw = messageIds[position];
            if (!SnowflakeParser.TryParse(raw, out var id))
            {
                throw SnowflakeParser.Failure(raw, $"messageIds[{position}]");
            }

            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }
}
