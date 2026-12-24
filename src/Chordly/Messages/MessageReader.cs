using Chordly.Access;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>Reads and formats message history; shared by channel and direct-message tools.</summary>
internal static class MessageReader
{
    /// <summary>How many messages Discord returns per request, and so how often a scan reports its progress.</summary>
    private const int PageSize = 100;

    /// <summary>Reads up to <paramref name="count"/> messages from a channel (before, after or around a message) and formats them, newest first.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="channelId">ID of the channel or direct-message channel.</param>
    /// <param name="count">How many messages to read (1-100).</param>
    /// <param name="before">Only messages before this ID, or null.</param>
    /// <param name="after">Only messages after this ID, or null.</param>
    /// <param name="around">Messages around this ID, or null.</param>
    /// <param name="tool">The calling tool's method name, for error hints.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model.</returns>
    public static async Task<string> ReadAsync(
        RestClient rest,
        ChannelId channelId,
        int count,
        string? before,
        string? after,
        string? around,
        string tool,
        CancellationToken cancellationToken)
    {
        ToolArguments.Range(count, 1, 100, nameof(count));

        var beforeId = MessageId.Optional(before, nameof(before));
        var afterId = MessageId.Optional(after, nameof(after));
        var aroundId = MessageId.Optional(around, nameof(around));
        if ((beforeId is null ? 0 : 1) + (afterId is null ? 0 : 1) + (aroundId is null ? 0 : 1) > 1)
        {
            throw new McpException("before, after, and around are mutually exclusive; provide only one.");
        }

        var messages = await DiscordErrors.RunAsync(async () =>
        {
            if (aroundId is { } center)
            {
                return (IReadOnlyList<RestMessage>)await rest.GetMessagesAroundAsync(channelId.Value, center.Value, count, cancellationToken: cancellationToken);
            }

            var pagination = new PaginationProperties<ulong>
            {
                From = (afterId ?? beforeId)?.Value,
                Direction = afterId is null ? PaginationDirection.Before : PaginationDirection.After,
                BatchSize = count,
            };

            return await rest.GetMessagesAsync(channelId.Value, pagination).Take(count).ToListAsync(cancellationToken);
        }, tool);

        var newestFirst = NewestFirst(messages);


        var sb = StringBuilders.Rent();
        sb.Append("**Retrieved ").Append(newestFirst.Count).Append(" messages:** \n");
        MessageFormatter.AppendAll(sb, newestFirst);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Scans the newest <paramref name="maxMessages"/> messages, newest first.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="channelId">ID of the channel.</param>
    /// <param name="maxMessages">How many messages to scan at most.</param>
    /// <param name="tool">The calling tool's method name, for error hints.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The messages, newest first.</returns>
    public static async Task<List<RestMessage>> ScanRecentAsync(RestClient rest, ChannelId channelId, int maxMessages, string tool, CancellationToken cancellationToken)
        => await DiscordErrors.RunAsync(
            async () => await CollectAsync(rest.GetMessagesAsync(channelId.Value, new PaginationProperties<ulong> { BatchSize = PageSize }), maxMessages, cancellationToken),
            tool);

    /// <summary>Scans up to <paramref name="maxMessages"/> messages posted after <paramref name="afterId"/>, oldest first.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="channelId">ID of the channel.</param>
    /// <param name="afterId">Only messages after this ID.</param>
    /// <param name="maxMessages">How many messages to scan at most.</param>
    /// <param name="tool">The calling tool's method name, for error hints.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The messages, oldest first as Discord returns them.</returns>
    public static async Task<List<RestMessage>> ScanAfterAsync(RestClient rest, ChannelId channelId, MessageId afterId, int maxMessages, string tool, CancellationToken cancellationToken)
        => await DiscordErrors.RunAsync(
            async () => await CollectAsync(rest.GetMessagesAsync(channelId.Value, new PaginationProperties<ulong> { From = afterId.Value, Direction = PaginationDirection.After, BatchSize = PageSize }), maxMessages, cancellationToken),
            tool);

    /// <summary>Reads messages until there are <paramref name="maxMessages"/> or no more, telling the client how far it is after each page and stopping as soon as the call is cancelled.</summary>
    /// <param name="source">The messages as Discord pages them.</param>
    /// <param name="maxMessages">How many messages to read at most.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The messages in the order they came.</returns>
    private static async Task<List<RestMessage>> CollectAsync(IAsyncEnumerable<RestMessage> source, int maxMessages, CancellationToken cancellationToken)
    {
        var messages = new List<RestMessage>(Math.Min(maxMessages, 1_000));
        await foreach (var message in source.Take(maxMessages).WithCancellation(cancellationToken))
        {
            messages.Add(message);
            if (messages.Count % PageSize == 0 && CallProgress.WantsReport(cancellationToken))
            {
                await CallProgress.ReportAsync(messages.Count, maxMessages, $"Read {messages.Count} messages", cancellationToken);
            }
        }

        return messages;
    }

    /// <summary>The messages newest first: the list itself when Discord already sent them in that order, a sorted copy otherwise.</summary>
    /// <param name="messages">The messages, in the order Discord sent them.</param>
    /// <returns>The messages, newest first.</returns>
    private static IReadOnlyList<RestMessage> NewestFirst(IReadOnlyList<RestMessage> messages)
    {
        var inOrder = true;
        for (var i = 1; i < messages.Count && inOrder; i++)
        {
            inOrder = messages[i - 1].Id > messages[i].Id;
        }

        if (inOrder)
        {
            return messages;
        }

        var copy = messages.ToArray();
        Array.Sort(copy, static (a, b) => b.Id.CompareTo(a.Id));
        return copy;
    }
}
