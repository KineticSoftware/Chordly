using BenchmarkDotNet.Attributes;
using Chordly.Benchmarks.Harness;

namespace Chordly.Benchmarks;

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
        Scenarios.Checked(Scenario, await _server.AnswerAsync(_request));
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

    [Params(Scenarios.Ping, Scenarios.ListRoles, Scenarios.ReadMessages)]
    public string Scenario { get; set; } = Scenarios.Ping;

    [GlobalSetup]
    public async Task Setup()
    {
        _server = await HttpServer.StartAsync();
        _request = _server.Request(Scenario);
        Scenarios.Checked(Scenario, await _server.AnswerAsync(_request));
    }

    [GlobalCleanup]
    public async Task Cleanup() => await _server.DisposeAsync();

    [Benchmark]
    public ValueTask<long> Call() => _server.ExchangeAsync(_request);
}
