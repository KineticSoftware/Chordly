using Chordly.Benchmarks.Harness;
using Chordly.Common;

namespace Chordly.Benchmarks.Profiling;

/// <summary>Each scenario on a warm server of its own, and the exact bytes one of its calls allocates.</summary>
internal static class Measurement
{
    private const string Http = "http:";
    private const string Discord = "discord:";
    private const int Rounds = 5;

    private static readonly string[] HttpScenarios = [Scenarios.Ping, Scenarios.ListRoles, Scenarios.ReadMessages];

    // Over real HTTP to a made-up Discord, for what the connection costs: a small answer, and lists read as objects and in place.
    private static readonly string[] DiscordScenarios = ["send_message", "get_server", Scenarios.ReadMessages, "list_channels_500"];

    /// <summary>Starts a server for each scenario whose name holds one of the filters and hands over its call. The answer is checked before and after.</summary>
    public static async Task ForEachAsync(string[] filters, Func<MeasuredCall, Task> measure)
    {
        var names = Scenarios.Names.Concat(HttpScenarios.Select(n => Http + n)).Concat(DiscordScenarios.Select(n => Discord + n))
            .Where(n => filters.Length == 0 || filters.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase)));
        foreach (var name in names)
        {
            Console.WriteLine($"Measuring {name}...");
            if (name.StartsWith(Http, StringComparison.Ordinal))
            {
                var scenario = name[Http.Length..];
                await using var server = await HttpServer.StartAsync();
                var request = server.Request(scenario);
                Scenarios.Checked(scenario, await server.AnswerAsync(request));
                await WarmAsync(name, scenario, () => server.ExchangeAsync(request), measure);
                Scenarios.Checked(scenario, await server.AnswerAsync(request));
            }
            else
            {
                var overHttp = name.StartsWith(Discord, StringComparison.Ordinal);
                var scenario = overHttp ? name[Discord.Length..] : name;
                using var discord = overHttp ? new LoopbackDiscord() : null;
                await using var server = await StdioServer.StartAsync(discord?.CreateClient(static network => new PooledRequestHandler(network)));
                var request = Scenarios.Line(scenario);
                Scenarios.Checked(scenario, await server.AnswerAsync(request));
                await WarmAsync(name, scenario, () => server.ExchangeAsync(request), measure);
                Scenarios.Checked(scenario, await server.AnswerAsync(request));
            }
        }
    }

    /// <summary>
    /// The lowest of several rounds: a one-off cost, such as a late recompilation, lands in one round; what a call allocates lands in
    /// every round. The figure is only right with a fixed number of GC heaps, which the project file sets.
    /// </summary>
    public static async Task<long> BytesPerCallAsync(MeasuredCall measured)
    {
        var lowest = long.MaxValue;
        for (var round = 0; round < Rounds; round++)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            for (var i = 0; i < measured.CallsPerRound; i++)
            {
                await measured.Call();
            }

            lowest = Math.Min(lowest, (GC.GetTotalAllocatedBytes(precise: true) - before) / measured.CallsPerRound);
        }

        return lowest;
    }

    private static async Task WarmAsync(string name, string scenario, Func<ValueTask<long>> call, Func<MeasuredCall, Task> measure)
    {
        // As many calls before the pause as in all the rounds after it, and the same again to run the new code.
        var callsPerRound = Scenarios.Calls(scenario);
        var warmUpCalls = Rounds * callsPerRound;
        var answer = 0L;
        for (var i = 0; i < warmUpCalls; i++)
        {
            answer = await call();
        }

        // Gives tiered compilation time to replace the first, slower code, which allocates differently.
        await Task.Delay(TimeSpan.FromSeconds(1));
        for (var i = 0; i < warmUpCalls; i++)
        {
            await call();
        }

        await measure(new MeasuredCall(name, call, answer, callsPerRound));
    }
}

/// <summary>A scenario on a warm server, ready to be measured.</summary>
/// <param name="Name">The scenario's name, with the transport when that is not stdio, or <c>discord:</c> when Discord is reached over HTTP.</param>
/// <param name="Call">Makes one call and gives the length of its answer.</param>
/// <param name="AnswerBytes">The length of an answer in bytes.</param>
/// <param name="CallsPerRound">How many calls to measure at a time.</param>
internal sealed record MeasuredCall(string Name, Func<ValueTask<long>> Call, long AnswerBytes, int CallsPerRound);
