using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using Chordly.Configuration;
using Chordly.Hosting.Http;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// The server on stateless HTTP, listening on a loopback port. The guard and the endpoint repeat what Program.cs does; the health
/// check and the tools page are left out. Requests go over one kept-alive
/// socket with bytes built in advance, so the client side allocates almost nothing.
/// </summary>
internal sealed class HttpServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly Socket _socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
    private readonly byte[] _buffer = new byte[256 * 1024];
    private int _port;

    private HttpServer()
    {
        var builder = WebApplication.CreateBuilder();
        ServerSetup.Add(builder.Services, builder.Logging, builder.Configuration)
            .WithHttpTransport(options => options.Stateless = true);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();

        var guard = new HttpGuard("http://127.0.0.1:0", new HttpAccessOptions());
        _app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (guard.Check(request.Path.Value ?? string.Empty, request.Headers.Host, request.Headers.Origin, request.Headers.Authorization) is var status and not 0)
            {
                context.Response.StatusCode = status;
                return;
            }

            await next(context);
        });
        _app.MapMcp("/mcp");
    }

    public static async Task<HttpServer> StartAsync()
    {
        var server = new HttpServer();
        await server._app.StartAsync();
        var address = server._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server._port = new Uri(address).Port;
        await server._socket.ConnectAsync(IPAddress.Loopback, server._port);
        return server;
    }

    public byte[] Request(string scenario)
    {
        var body = Scenarios.Body(scenario);
        var head = string.Create(
            CultureInfo.InvariantCulture,
            $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{_port}\r\nContent-Type: application/json\r\nAccept: application/json, text/event-stream\r\nContent-Length: {body.Length}\r\n\r\n");
        return [.. Encoding.ASCII.GetBytes(head), .. body];
    }

    /// <summary>Sends one request and reads its whole answer.</summary>
    /// <returns>The length of the answer in bytes, headers included.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<long> ExchangeAsync(byte[] request)
    {
        await _socket.SendAsync(request.AsMemory(), SocketFlags.None);
        var total = 0;
        while (true)
        {
            var read = await _socket.ReceiveAsync(_buffer.AsMemory(total), SocketFlags.None);
            if (read == 0)
            {
                throw new InvalidOperationException("The server closed the connection.");
            }

            total += read;
            if (IsComplete(_buffer.AsSpan(0, total)))
            {
                return total;
            }
        }
    }

    public async Task<string> AnswerAsync(byte[] request) => Encoding.UTF8.GetString(_buffer, 0, (int)await ExchangeAsync(request));

    public async ValueTask DisposeAsync()
    {
        _socket.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private static bool IsComplete(ReadOnlySpan<byte> answer)
    {
        var headerEnd = answer.IndexOf("\r\n\r\n"u8);
        if (headerEnd < 0)
        {
            return false;
        }

        var lengthAt = answer[..headerEnd].IndexOf("Content-Length: "u8);
        if (lengthAt < 0)
        {
            // Chunked: the last chunk is empty.
            return answer.EndsWith("\r\n0\r\n\r\n"u8);
        }

        var digits = answer[(lengthAt + "Content-Length: ".Length)..];
        return System.Buffers.Text.Utf8Parser.TryParse(digits, out int length, out _) && answer.Length >= headerEnd + 4 + length;
    }
}
