using Chordly.Benchmarks.Harness;

namespace Chordly.Benchmarks.Profiling;

/// <summary>Each scenario on a warm server of its own, and the exact bytes one of its calls allocates.</summary>
internal static class Measurement
{
    private const string Http = "http:";
    private const int WarmUpCalls = 500;
    private const int Rounds = 5;
    private const int CallsPerRound = 100;

    private static readonly string[] HttpScenarios = [Scenarios.Ping, "list_roles_50", "read_messages_100"];

    /// <summary>Starts a server for each scenario whose name holds one of the filters and hands over its call. The answer is checked before and after.</summary>
    public static async Task ForEachAsync(string[] filters, Func<string, Func<ValueTask<long>>, long, Task> measure)
    {
        var names = Scenarios.Names.Concat(HttpScenarios.Select(n => Http + n))
            .Where(n => filters.Length == 0 || filters.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase)));
        foreach (var name in names)
        {
            Console.WriteLine($"Measuring {name}...");
            if (name.StartsWith(Http, StringComparison.Ordinal))
            {
                await using var server = await HttpServer.StartAsync();
                var request = server.Request(name[Http.Length..]);
                Answers.Checked(name, await server.AnswerAsync(request));
                await WarmAsync(name, () => server.ExchangeAsync(request), measure);
                Answers.Checked(name, await server.AnswerAsync(request));
            }
            else
            {
                await using var server = await StdioServer.StartAsync();
                var request = Scenarios.Line(name);
                Answers.Checked(name, await server.AnswerAsync(request));
                await WarmAsync(name, () => server.ExchangeAsync(request), measure);
                Answers.Checked(name, await server.AnswerAsync(request));
            }
        }
    }

    /// <summary>
    /// The lowest of several rounds: a one-off cost, such as a late recompilation, lands in one round; what a call allocates lands in
    /// every round. The figure is only right with a fixed number of GC heaps, which the project file sets.
    /// </summary>
    public static async Task<long> BytesPerCallAsync(Func<ValueTask<long>> call)
    {
        var lowest = long.MaxValue;
        for (var round = 0; round < Rounds; round++)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            for (var i = 0; i < CallsPerRound; i++)
            {
                await call();
            }

            lowest = Math.Min(lowest, (GC.GetTotalAllocatedBytes(precise: true) - before) / CallsPerRound);
        }

        return lowest;
    }

    private static async Task WarmAsync(string name, Func<ValueTask<long>> call, Func<string, Func<ValueTask<long>>, long, Task> measure)
    {
        var answer = 0L;
        for (var i = 0; i < WarmUpCalls; i++)
        {
            answer = await call();
        }

        // Gives tiered compilation time to replace the first, slower code, which allocates differently.
        await Task.Delay(TimeSpan.FromSeconds(1));
        for (var i = 0; i < WarmUpCalls; i++)
        {
            await call();
        }

        await measure(name, call, answer);
    }
}
