using System.Globalization;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>
/// The search through one channel, which Discord has no call for: its newest messages are read page by page and looked through here.
/// Each page is read in place and given back before the next one is asked for, so only the text of the matches is kept.
/// </summary>
/// <param name="searchText">The text looked for, ignoring case.</param>
internal sealed class ChannelSearch(string searchText) : IDisposable
{
    /// <summary>How many messages Discord returns per request, and so how often the search reports its progress.</summary>
    internal const int PageSize = 100;

    // The matches as they will be shown. Taken at the first match, so a search that finds nothing holds none of the shared builders
    // while it waits for Discord.
    private StringBuilder? _matches;

    /// <summary>How many messages were looked through.</summary>
    public int Scanned { get; private set; }

    /// <summary>How many of them have the text.</summary>
    public int Found { get; private set; }

    /// <summary>Searches a channel's newest messages, telling the client how far it is after each page and stopping when the call is cancelled.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="searchText">The text to look for, ignoring case.</param>
    /// <param name="maxMessages">How many messages to look through at most.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model: the matches, newest first.</returns>
    public static async Task<string> RunAsync(RestClient rest, ChannelId channel, string searchText, int maxMessages, CancellationToken cancellationToken)
    {
        using var search = new ChannelSearch(searchText);
        MessageId? before = null;
        do
        {
            using var page = await RawRest.GetChannelListAsync(
                rest,
                $"/channels/{channel}/messages",
                channel,
                cancellationToken,
                before is { } id ? $"?limit={PageSize}&before={id}" : $"?limit={PageSize}");
            var earlier = search.Scanned;
            before = search.Add(page.Root, maxMessages);
            if (search.Scanned - earlier == PageSize && CallProgress.WantsReport(cancellationToken))
            {
                await CallProgress.ReportAsync(search.Scanned, maxMessages, $"Read {search.Scanned} messages", cancellationToken);
            }
        }
        while (before is not null);

        return search.ToText();
    }

    /// <summary>Looks through one page and keeps the text of its matches.</summary>
    /// <param name="page">The page as Discord sent it, newest message first.</param>
    /// <param name="maxMessages">How many messages to look through at most, those of earlier pages included.</param>
    /// <returns>ID of the page's last message when there may be more to look through before it, or null at the end.</returns>
    internal MessageId? Add(JsonElement page, int maxMessages)
    {
        ulong last = 0;
        foreach (var message in page.EnumerateArray())
        {
            if (Scanned == maxMessages)
            {
                return null;
            }

            Scanned++;
            last = message.GetProperty("id"u8).GetId();
            if (!Matches(message))
            {
                continue;
            }

            Found++;
            if (_matches is null)
            {
                _matches = StringBuilders.Rent();
            }
            else
            {
                _matches.Append('\n');
            }

            MessageFormatter.AppendJson(_matches, message, NetCord.Snowflake.Timestamp(last));
        }

        // A page that is not full is the start of the channel.
        return Scanned < maxMessages && page.GetArrayLength() == PageSize ? new MessageId(last) : null;
    }

    /// <summary>The answer. Call it once, at the end.</summary>
    /// <returns>The text.</returns>
    internal string ToText()
    {
        if (_matches is not { } matches)
        {
            return $"No messages containing '{searchText}' in the {Scanned.ToString(CultureInfo.InvariantCulture)} most recent messages.";
        }

        _matches = null;
        return StringBuilders.ToStringAndReturn(
            matches, string.Create(CultureInfo.InvariantCulture, $"**Found {Found} matching messages (scanned {Scanned}):** \n"));
    }

    /// <summary>Gives the text builder back when the search failed or was cancelled before its answer was made.</summary>
    public void Dispose()
    {
        if (_matches is { } matches)
        {
            _matches = null;
            StringBuilders.Return(matches);
        }
    }

    /// <summary>Whether a message, its poll or what it forwards has the text.</summary>
    /// <param name="message">The message as Discord sent it.</param>
    /// <returns>True when it has.</returns>
    private bool Matches(JsonElement message)
    {
        if (message.Field("content"u8).ContainsText(searchText) || PollText.Contains(message.Field("poll"u8), searchText))
        {
            return true;
        }

        var snapshots = MessageFormatter.Snapshots(message);
        if (snapshots.ValueKind == JsonValueKind.Array)
        {
            foreach (var snapshot in snapshots.EnumerateArray())
            {
                if (snapshot.Field("message"u8).Field("content"u8).ContainsText(searchText))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
