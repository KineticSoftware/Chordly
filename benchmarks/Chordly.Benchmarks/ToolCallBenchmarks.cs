using BenchmarkDotNet.Attributes;
using Chordly.Benchmarks.Harness;

namespace Chordly.Benchmarks;

/// <summary>Checks a scenario's answer once, so a broken one is not measured as if it were fast.</summary>
internal static class Answers
{
    public static string Checked(string scenario, string answer)
        => answer.Contains("\"result\"", StringComparison.Ordinal) && !answer.Contains("\"isError\":true", StringComparison.Ordinal)
            ? answer
            : throw new InvalidOperationException($"{scenario} failed: {answer}");
}

/// <summary>A whole tool call on the stream transport: the request line in, the answer line out.</summary>
[MemoryDiagnoser]
public class ToolCallBenchmarks
{
    private StdioServer _server = null!;
    private byte[] _request = null!;

    [ParamsSource(nameof(ScenarioNames))]
    public string Scenario { get; set; } = Scenarios.Ping;

    public static IEnumerable<string> ScenarioNames => Scenarios.Names;

    [GlobalSetup]
    public async Task Setup()
    {
        _server = await StdioServer.StartAsync();
        _request = Scenarios.Line(Scenario);
        Answers.Checked(Scenario, await _server.AnswerAsync(_request));
    }

    [GlobalCleanup]
    public async Task Cleanup() => await _server.DisposeAsync();

    [Benchmark]
    public ValueTask<long> Call() => _server.ExchangeAsync(_request);
}

/// <summary>The same calls over stateless HTTP, to show what that transport adds.</summary>
[MemoryDiagnoser]
public class HttpToolCallBenchmarks
{
    private HttpServer _server = null!;
    private byte[] _request = null!;

    [Params(Scenarios.Ping, "list_roles_50", "read_messages_100")]
    public string Scenario { get; set; } = Scenarios.Ping;

    [GlobalSetup]
    public async Task Setup()
    {
        _server = await HttpServer.StartAsync();
        _request = _server.Request(Scenario);
        Answers.Checked(Scenario, await _server.AnswerAsync(_request));
    }

    [GlobalCleanup]
    public async Task Cleanup() => await _server.DisposeAsync();

    [Benchmark]
    public ValueTask<long> Call() => _server.ExchangeAsync(_request);
}
