using BenchmarkDotNet.Attributes;
using Chordly.Benchmarks.Harness;
using Chordly.Common;
using NetCord.Rest;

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

/// <summary>
/// Whole calls that reach a made-up Discord over real HTTP, with Chordly's request handler and with NetCord's. The others leave out
/// what <see cref="HttpClient"/> costs.
/// </summary>
[MemoryDiagnoser]
public class DiscordHttpBenchmarks
{
    private LoopbackDiscord _discord = null!;
    private StdioServer _server = null!;
    private byte[] _request = null!;

    [Params("send_message", "get_server", Scenarios.ReadMessages, "list_channels_500")]
    public string Scenario { get; set; } = Scenarios.ReadMessages;

    [Params("NetCord", "Chordly")]
    public string Handler { get; set; } = "Chordly";

    [GlobalSetup]
    public async Task Setup()
    {
        _discord = new LoopbackDiscord();
        _server = await StdioServer.StartAsync(_discord.CreateClient(Handler == "NetCord" ? static network => new RestRequestHandler(network) : static network => new PooledRequestHandler(network)));
        _request = Scenarios.Line(Scenario);
        Scenarios.Checked(Scenario, await _server.AnswerAsync(_request));
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _server.DisposeAsync();
        _discord.Dispose();
    }

    [Benchmark]
    public ValueTask<long> Call() => _server.ExchangeAsync(_request);
}
