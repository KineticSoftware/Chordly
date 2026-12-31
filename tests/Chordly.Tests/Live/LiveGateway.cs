namespace Chordly.Tests.Live;

/// <summary>
/// Lets one part of the run at a time connect the test bot to the gateway. Discord lets a bot identify there once in five seconds,
/// whichever process does it. Any number of connections can then stay open together.
/// </summary>
/// <param name="time">The clock.</param>
/// <param name="between">The least time from one connection to the start of the next.</param>
internal sealed class LiveGateway(TimeProvider time, TimeSpan between) : IDisposable
{
    /// <summary>Discord's five seconds, and one to spare.</summary>
    public static readonly TimeSpan BetweenConnections = TimeSpan.FromSeconds(6);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private long? _last;

    /// <summary>Waits for a turn and connects.</summary>
    /// <typeparam name="T">What the connection is.</typeparam>
    /// <param name="connect">Connects, and returns once Discord has said that the bot is connected.</param>
    /// <returns>The connection.</returns>
    public async Task<T> ConnectAsync<T>(Func<Task<T>> connect)
    {
        await _turn.WaitAsync(LiveStop.Token);
        try
        {
            if (_last is { } last && between - time.GetElapsedTime(last) is { Ticks: > 0 } wait)
            {
                await Task.Delay(wait, time, LiveStop.Token);
            }

            return await connect();
        }
        finally
        {
            _last = time.GetTimestamp(); // also after a try that failed, which Discord counts all the same
            _turn.Release();
        }
    }

    public void Dispose() => _turn.Dispose();
}
