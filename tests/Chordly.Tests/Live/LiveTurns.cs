using System.Collections.Concurrent;

namespace Chordly.Tests.Live;

/// <summary>
/// Lets the parts of a run take turns at what Discord allows only a few times a minute for the whole server. Of several calls that
/// wait for such a limit the client library lets any one go first, so an unlucky one could reach Chordly's time limit. Here they go
/// in the order they came, and a call only starts, and its time only runs, once it has its turn. The test bot's connection has a turn
/// as well, see <see cref="Connection"/>.
/// </summary>
internal sealed class LiveTurns : IDisposable
{
    /// <summary>
    /// The turn for what needs the test bot's connection to last, and for what may end it. Discord ends all of a bot's connections (code 4003)
    /// when one of its privileged intents is switched off, whether they asked for it or not (discord-api-docs, issue 6970), and takes the bot
    /// out of voice with that. What only connects, and does without the connection afterwards, needs no turn.
    /// </summary>
    public const string Connection = "connection";

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _turns = new(StringComparer.Ordinal);

    /// <summary>The limit of the whole server that a call counts against.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <returns>A name for the limit, or null when the call has none worth a turn.</returns>
    /// <remarks>
    /// Measured on 2026-12-30: ten reads of the channel list a minute; one read of the event list in ten seconds; and for searches, of
    /// messages and of a forum's posts together, a burst of about twenty and then one request in about six seconds.
    /// </remarks>
    public static string? LimitOf(string tool, (string Name, object? Value)[] arguments) => tool switch
    {
        "search_messages" when !Has(arguments, "channelId") => "search", // within a channel Chordly reads its messages instead
        "list_threads" when Array.Exists(arguments, argument => argument is { Value: not null, Name: not ("channelId" or "status" or "guildId") }) => "search",
        "list_threads" when !Has(arguments, "channelId") => "channels",
        "get_server" or "list_channels" or "reorder_channels" => "channels",
        "get_events" when !Has(arguments, "eventId") => "events",
        _ => null,
    };

    /// <summary>Makes a call once those that count against the same limit and came before it are done.</summary>
    /// <typeparam name="T">What the call gives.</typeparam>
    /// <param name="limit">The limit, or null for a call that need not wait.</param>
    /// <param name="call">Makes the call.</param>
    /// <returns>What the call gave.</returns>
    public async Task<T> TakeAsync<T>(string? limit, Func<Task<T>> call)
    {
        if (limit is null)
        {
            return await call();
        }

        var turn = _turns.GetOrAdd(limit, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(LiveStop.Token);
        try
        {
            return await call();
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Does something once what waits for the same turn and came before it is done.</summary>
    /// <param name="turn">The turn, such as <see cref="Connection"/>.</param>
    /// <param name="work">Does it.</param>
    public Task TakeAsync(string turn, Func<Task> work) => TakeAsync(turn, async () =>
    {
        await work();
        return true;
    });

    public void Dispose()
    {
        foreach (var turn in _turns.Values)
        {
            turn.Dispose();
        }
    }

    private static bool Has((string Name, object? Value)[] arguments, string name) => Array.Exists(arguments, argument => argument.Name == name && argument.Value is not null);
}
