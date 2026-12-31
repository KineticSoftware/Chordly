namespace Chordly.Tests.Live;

/// <summary>The part of the run that does several things at the same time.</summary>
internal sealed partial class LiveRun
{
    /// <summary>Whose turn it is to connect the test bot to the gateway.</summary>
    public LiveGateway Gateway { get; private init; } = new(TimeProvider.System, LiveGateway.BetweenConnections);

    /// <summary>
    /// Held during a search of the whole server. Discord allows one in about twelve seconds, and of several calls that wait for that
    /// the client library lets any one go first, so an unlucky one could reach Chordly's time limit. Here they go in the order they came.
    /// </summary>
    internal SemaphoreSlim SearchTurn { get; private init; } = new(1, 1);

    /// <summary>
    /// Runs some parts of the run at the same time, each on a run of its own, and waits for all of them. Their lines and times then
    /// go in this run's report, one part after the other. An exception ends the part it is in and is one failed line.
    /// </summary>
    /// <remarks>
    /// Only parts that cannot disturb each other belong together. The bot's intents, the server's template and pauses, and anything
    /// that is counted or put in order for the whole server are shared by every step.
    /// </remarks>
    /// <param name="parts">What the report calls each part, and its steps, which must use the run they are given.</param>
    public Task SideBySideAsync(params (string Name, Func<LiveRun, Task> Steps)[] parts) => SideBySideAsync(LiveStop.Token, parts);

    /// <summary>As the other, for a run that stops with a token of its own.</summary>
    /// <param name="stop">What stops the run. Once it does, an exception is not kept as a line but ends the run.</param>
    /// <param name="parts">The parts.</param>
    internal async Task SideBySideAsync(CancellationToken stop, params (string Name, Func<LiveRun, Task> Steps)[] parts)
    {
        var lanes = Array.ConvertAll(parts, _ => new LiveRun(_live, _preview, _dataDirectory, _beforeAnotherTry)
        {
            _guildId = _guildId,
            _takeServer = _takeServer,
            Coverage = Coverage,
            Gateway = Gateway,
            SearchTurn = SearchTurn,
            Times = Times.Beside(),
        });
        try
        {
            await Task.WhenAll(parts.Zip(lanes, (part, lane) => lane.LaneAsync(part.Name, part.Steps, stop)));
        }
        finally
        {
            Steps.AddRange(lanes.SelectMany(lane => lane.Steps));
            Times.Join(lanes.Select(lane => lane.Times));
        }
    }

    /// <summary>Whether a call searches the whole server and not one channel, whose messages Chordly reads instead.</summary>
    private static bool SearchesServer(string tool, (string Name, object? Value)[] arguments)
        => tool == "search_messages" && !Array.Exists(arguments, argument => argument is { Name: "channelId", Value: not null });

    private async Task LaneAsync(string name, Func<LiveRun, Task> steps, CancellationToken stop)
    {
        Times.Section(name);
        try
        {
            await steps(this);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            Fail(name, "the rest of this part", "It stopped here: " + LiveGuards.Note(e));
        }
    }
}
