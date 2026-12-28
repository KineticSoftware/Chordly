using System.Buffers;
using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using NetCord;
using NetCord.Rest;
using NetCord.Rest.RateLimits;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// The answers of <see cref="CannedDiscord"/> over real HTTP on a loopback port, for what <see cref="HttpClient"/> costs. Long answers
/// come in chunks and without a length, as Discord sends them. Its own side works in buffers made in advance, so almost everything
/// allocated during a call is the client's. TLS, HTTP/2 and rate-limit headers are not part of it.
/// </summary>
internal sealed class LoopbackDiscord : IDisposable
{
    /// <summary>The longest answer sent with its length.</summary>
    private const int LongestWithLength = 4 * 1024;

    private const int Chunk = 16 * 1024;

    private readonly Socket _listener = new(SocketType.Stream, ProtocolType.Tcp);
    private readonly Uri _address;

    public LoopbackDiscord()
    {
        _listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        _listener.Listen();
        _address = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndPoint!).Port}");
        _ = AcceptAsync();
    }

    /// <summary>A client whose requests go to this server.</summary>
    /// <param name="handler">Makes the request handler around the connection.</param>
    /// <returns>The client.</returns>
    public RestClient CreateClient(Func<HttpMessageHandler, IRestRequestHandler> handler) => new(new BotToken(Fixtures.Token), new RestClientConfiguration
    {
        RequestHandler = handler(Connect()),
        RateLimitManager = new RateLimitManager(new RateLimitManagerConfiguration { GlobalRateLimit = int.MaxValue }),
    });

    /// <summary>A connection that sends to this server what is meant for Discord.</summary>
    /// <returns>The connection.</returns>
    public HttpMessageHandler Connect() => new Redirect(_address);

    public void Dispose() => _listener.Dispose();

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                _ = ServeAsync(await _listener.AcceptAsync());
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The server was disposed.
        }
    }

    private static async Task ServeAsync(Socket socket)
    {
        using var owned = socket;
        socket.NoDelay = true;
        var request = new byte[64 * 1024];
        var answer = new byte[Chunk + 256];
        try
        {
            while (await ReceiveAsync(socket, request) is var headerEnd and > 0)
            {
                await SendAsync(socket, Answer(request.AsSpan(0, headerEnd)), answer);
            }
        }
        catch (SocketException)
        {
            // The client is gone.
        }
    }

    /// <summary>Receives one request with its body.</summary>
    /// <param name="socket">The connection.</param>
    /// <param name="buffer">Where to put it.</param>
    /// <returns>The length of its first line and headers, or 0 when the client is done.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    private static async ValueTask<int> ReceiveAsync(Socket socket, byte[] buffer)
    {
        var total = 0;
        while (true)
        {
            var read = await socket.ReceiveAsync(buffer.AsMemory(total), SocketFlags.None);
            if (read == 0)
            {
                return 0;
            }

            total += read;
            var headerEnd = buffer.AsSpan(0, total).IndexOf("\r\n\r\n"u8);
            if (headerEnd >= 0 && IsWhole(buffer.AsSpan(0, headerEnd), buffer.AsSpan(headerEnd + 4, total - headerEnd - 4)))
            {
                return headerEnd;
            }
        }
    }

    /// <summary>Whether a request's body has arrived to its end. NetCord sends a body in chunks, and the last chunk is empty.</summary>
    /// <param name="head">The first line and the headers.</param>
    /// <param name="body">What has arrived after them.</param>
    /// <returns>True when nothing is missing.</returns>
    private static bool IsWhole(ReadOnlySpan<byte> head, ReadOnlySpan<byte> body)
    {
        if (head.IndexOf("\r\nTransfer-Encoding: chunked"u8) >= 0)
        {
            return body.EndsWith("\r\n0\r\n\r\n"u8);
        }

        var name = "\r\nContent-Length: "u8;
        var at = head.IndexOf(name);
        return at < 0 || (Utf8Parser.TryParse(head[(at + name.Length)..], out int length, out _) && body.Length >= length);
    }

    private static byte[] Answer(ReadOnlySpan<byte> head)
    {
        // The first line: method, address, version.
        var line = head[..head.IndexOf("\r\n"u8)];
        var space = line.IndexOf((byte)' ');
        var target = line[(space + 1)..line.LastIndexOf((byte)' ')];
        Span<char> address = stackalloc char[target.Length];
        Encoding.ASCII.GetChars(target, address);
        return CannedDiscord.Answer(line[..space].SequenceEqual("GET"u8), address);
    }

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private static async ValueTask SendAsync(Socket socket, byte[] body, byte[] buffer)
    {
        if (body.Length <= LongestWithLength)
        {
            await SendAllAsync(socket, buffer.AsMemory(0, Whole(body, buffer)));
            return;
        }

        var length = Write(buffer, "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n"u8);
        for (var sent = 0; sent < body.Length; sent += Chunk)
        {
            length += ChunkOf(body.AsSpan(sent, Math.Min(Chunk, body.Length - sent)), buffer.AsSpan(length));
            await SendAllAsync(socket, buffer.AsMemory(0, length));
            length = 0;
        }

        await SendAllAsync(socket, buffer.AsMemory(0, Write(buffer, "0\r\n\r\n"u8)));
    }

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private static async ValueTask SendAllAsync(Socket socket, ReadOnlyMemory<byte> bytes)
    {
        while (!bytes.IsEmpty)
        {
            bytes = bytes[await socket.SendAsync(bytes, SocketFlags.None)..];
        }
    }

    private static int Whole(ReadOnlySpan<byte> body, Span<byte> buffer)
    {
        var length = Write(buffer, "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "u8);
        Utf8Formatter.TryFormat(body.Length, buffer[length..], out var digits);
        length += digits;
        length += Write(buffer[length..], "\r\n\r\n"u8);
        return length + Write(buffer[length..], body);
    }

    private static int ChunkOf(ReadOnlySpan<byte> part, Span<byte> buffer)
    {
        Utf8Formatter.TryFormat(part.Length, buffer, out var length, new StandardFormat('X'));
        length += Write(buffer[length..], "\r\n"u8);
        length += Write(buffer[length..], part);
        return length + Write(buffer[length..], "\r\n"u8);
    }

    private static int Write(Span<byte> buffer, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(buffer);
        return bytes.Length;
    }

    /// <summary>Sends to this server what is meant for Discord. NetCord always writes an https address.</summary>
    /// <param name="address">This server.</param>
    private sealed class Redirect(Uri address) : DelegatingHandler(new SocketsHttpHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri = new Uri(address, request.RequestUri!.PathAndQuery);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
