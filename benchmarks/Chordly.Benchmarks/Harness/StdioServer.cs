using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using Chordly.Hosting;
using NetCord.Rest;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// The server on its stdio transport, over pipes in this process, driven by raw JSON-RPC lines. There is no MCP client, so apart from a few
/// pooled reads everything allocated during a call is the server's.
/// </summary>
internal sealed class StdioServer : IAsyncDisposable
{
    private readonly Pipe _toServer = new();
    private readonly Pipe _fromServer = new();
    private readonly Stream _input;
    private readonly IHost _host;

    private StdioServer(RestClient? discord)
    {
        _input = _toServer.Writer.AsStream();

        var builder = Host.CreateApplicationBuilder();
        ServerSetup.Add(builder.Services, builder.Logging, builder.Configuration, discord)
            .WithChordlyStdio(() => _toServer.Reader.AsStream(), () => _fromServer.Writer.AsStream());
        _host = builder.Build();
    }

    /// <summary>Starts the server.</summary>
    /// <param name="discord">The client to use, or null for one with canned answers and no HTTP.</param>
    /// <returns>The server, ready for calls.</returns>
    public static async Task<StdioServer> StartAsync(RestClient? discord = null)
    {
        var server = new StdioServer(discord);
        await server._host.StartAsync();
        await server.AnswerAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"bench","version":"1"}}}"""u8.ToArray());
        await server._input.WriteAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""u8.ToArray());
        await server._input.WriteAsync("\n"u8.ToArray());
        return server;
    }

    /// <summary>Sends one newline-terminated request and reads past the answer's line.</summary>
    /// <returns>The length of the answer in bytes.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<long> ExchangeAsync(byte[] line)
    {
        await _input.WriteAsync(line);
        var output = _fromServer.Reader;
        long length = 0;
        while (true)
        {
            var read = await output.ReadAsync();
            if (read.Buffer.PositionOf((byte)'\n') is { } end)
            {
                length += read.Buffer.Slice(0, end).Length;
                output.AdvanceTo(read.Buffer.GetPosition(1, end));
                return length;
            }

            ThrowIfEnded(read);
            length += read.Buffer.Length;
            output.AdvanceTo(read.Buffer.End);
        }
    }

    /// <summary>Like <see cref="ExchangeAsync"/>, keeping the answer, to check that a scenario does what it says.</summary>
    public async Task<string> AnswerAsync(byte[] request)
    {
        await _input.WriteAsync(request);
        if (request[^1] != '\n')
        {
            await _input.WriteAsync("\n"u8.ToArray());
        }

        var answer = new MemoryStream();
        var output = _fromServer.Reader;
        while (true)
        {
            var read = await output.ReadAsync();
            if (read.Buffer.PositionOf((byte)'\n') is { } end)
            {
                answer.Write(read.Buffer.Slice(0, end).ToArray());
                output.AdvanceTo(read.Buffer.GetPosition(1, end));
                return Encoding.UTF8.GetString(answer.ToArray());
            }

            ThrowIfEnded(read);
            answer.Write(read.Buffer.ToArray());
            output.AdvanceTo(read.Buffer.End);
        }
    }

    private static void ThrowIfEnded(ReadResult read)
    {
        if (read.IsCompleted)
        {
            throw new InvalidOperationException("The server stopped before it answered.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _toServer.Writer.CompleteAsync();
        await _host.StopAsync();
        _host.Dispose();
    }
}
