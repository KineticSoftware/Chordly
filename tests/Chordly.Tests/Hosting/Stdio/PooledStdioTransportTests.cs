using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chordly.Hosting.Stdio;
using Chordly.Tests.Support;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Chordly.Tests.Hosting.Stdio;

/// <summary>Chordly's stdio transport against the MCP library's, which it stands in for.</summary>
public class PooledStdioTransportTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Input that says nothing until the transport is disposed.</summary>
    private static Stream Silence() => new Pipe().Reader.AsStream();

    private static JsonRpcResponse Answer(long id, string text)
        => new() { Id = new RequestId(id), Result = JsonNode.Parse($$"""{"content":[{"type":"text","text":{{JsonSerializer.Serialize(text)}}}],"isError":false}""") };

    /// <summary>Messages of every kind the server sends, with text that an encoder could write in more than one way.</summary>
    private static JsonRpcMessage[] Messages() =>
    [
        Answer(1, "plain"),
        Answer(2, "`code` \"quoted\" <tag> & 'x' + \\ café 🎉 \u2028 \u2029 \u0085 \u007f \t\r\n end"),
        Answer(3, "lone \ud800 surrogate"),
        Answer(4, new string('`', 100_000)), // longer than the first array, so it is exchanged while writing
        new JsonRpcError { Id = new RequestId("five"), Error = new JsonRpcErrorDetail { Code = -32602, Message = "No." } },
        new JsonRpcNotification { Method = "notifications/progress", Params = JsonNode.Parse("""{"progressToken":1,"progress":0.5}""") },
        new JsonRpcRequest { Id = new RequestId(6), Method = "elicitation/create" },
    ];

    private static async Task<byte[]> SentBy(Func<Stream, Stream, StreamServerTransport> create, params JsonRpcMessage[] messages)
    {
        var output = new MemoryStream();
        await using var transport = create(Silence(), output);
        foreach (var message in messages)
        {
            await transport.SendMessageAsync(message, Token);
        }

        return output.ToArray();
    }

    [Fact]
    public async Task The_bytes_sent_are_the_ones_the_librarys_transport_sends()
    {
        var messages = Messages();

        var expected = await SentBy((input, output) => new StreamServerTransport(input, output), messages);
        var sent = await SentBy((input, output) => new PooledStdioTransport(input, output), messages);

        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(sent));
        Assert.Equal(messages.Length, sent.Count(b => b == '\n'));
    }

    [Fact]
    public async Task A_message_is_flushed_when_it_is_sent()
    {
        using var written = new MemoryStream();
        // As in production: a short answer stays in the buffer unless it is flushed, and the client waits for it.
        await using var transport = new PooledStdioTransport(Silence(), new BufferedStream(written, 4096));

        await transport.SendMessageAsync(Answer(15, "short"), Token);

        Assert.EndsWith("\n", Encoding.UTF8.GetString(written.ToArray()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_message_nested_deeper_than_the_library_writes_is_refused_as_the_library_refuses_it()
    {
        var deep = new string('[', 100) + new string(']', 100);
        var message = new JsonRpcResponse { Id = new RequestId(16), Result = JsonNode.Parse(deep, documentOptions: new JsonDocumentOptions { MaxDepth = 200 }) };

        await Assert.ThrowsAsync<IOException>(() => SentBy((input, output) => new StreamServerTransport(input, output), message));
        await Assert.ThrowsAsync<IOException>(() => SentBy((input, output) => new PooledStdioTransport(input, output), message));
    }

    [Fact]
    public async Task Messages_sent_at_the_same_time_do_not_mix()
    {
        using var written = new MemoryStream();
        await using var transport = new PooledStdioTransport(Silence(), new SlowStream(written));

        await Task.WhenAll(Enumerable.Range(1, 40).Select(i => transport.SendMessageAsync(Answer(i, new string((char)('a' + (i % 26)), 20_000 + i)), Token)))
            .WaitAsync(Patience, Token);

        var lines = Encoding.UTF8.GetString(written.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var texts = lines.Select(line => JsonNode.Parse(line)!).ToDictionary(node => (int)node["id"]!, node => (string)node["result"]!["content"]![0]!["text"]!);
        Assert.Equal(40, texts.Count);
        Assert.All(texts, pair => Assert.Equal(new string((char)('a' + (pair.Key % 26)), 20_000 + pair.Key), pair.Value));
    }

    [Fact]
    public async Task A_message_that_cannot_be_read_is_answered_through_this_transport()
    {
        var input = new Pipe();
        var output = new Pipe();
        var logs = new CapturedLogs();
        using var factory = LoggerFactory.Create(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        await using var transport = new PooledStdioTransport(input.Reader.AsStream(), output.Writer.AsStream(), "test", factory);

        await input.Writer.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":5}\n"u8.ToArray(), Token);
        using var reader = new StreamReader(output.Reader.AsStream());
        var answer = await reader.ReadLineAsync(Token).AsTask().WaitAsync(Patience, Token); // a lost answer fails, rather than hangs

        Assert.Equal(7, (int)JsonNode.Parse(answer!)!["id"]!);
        Assert.NotNull(JsonNode.Parse(answer!)!["error"]);
        // Sent by this transport, not the library's: it is this one's line in the log, with what was sent.
        Assert.Contains(logs.Lines, line => line.Level == LogLevel.Trace && line.Message == "Sending message: " + answer
            && line.Category == typeof(PooledStdioTransport).FullName);
    }

    [Fact]
    public async Task A_write_that_fails_is_reported_and_the_next_message_goes_out()
    {
        using var written = new MemoryStream();
        var output = new SlowStream(written) { Fail = new InvalidOperationException("broken") };
        var logs = new CapturedLogs();
        using var factory = LoggerFactory.Create(logging => logging.AddProvider(logs));
        await using var transport = new PooledStdioTransport(Silence(), output, loggerFactory: factory);

        var error = await Assert.ThrowsAsync<IOException>(() => transport.SendMessageAsync(Answer(8, "lost"), Token));
        output.Fail = null;
        await transport.SendMessageAsync(Answer(9, "kept"), Token);

        Assert.Equal("broken", error.InnerException?.Message);
        Assert.Contains(logs.Lines, line => line.Level == LogLevel.Error && line.Message == "Sending the message with ID 8 failed");
        var sent = Encoding.UTF8.GetString(written.ToArray());
        Assert.DoesNotContain("lost", sent, StringComparison.Ordinal);
        Assert.EndsWith("\n", sent, StringComparison.Ordinal);
        Assert.Equal(9, (int)JsonNode.Parse(sent)!["id"]!);
    }

    [Fact]
    public async Task A_cancelled_send_is_cancelled_and_not_reported_as_a_failure()
    {
        using var written = new MemoryStream();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var output = new SlowStream(written) { OnWrite = cancel.Cancel };
        var logs = new CapturedLogs();
        using var factory = LoggerFactory.Create(logging => logging.AddProvider(logs));
        await using var transport = new PooledStdioTransport(Silence(), output, loggerFactory: factory);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.SendMessageAsync(Answer(10, "stopped"), cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.SendMessageAsync(Answer(11, "never begun"), cancel.Token));
        output.OnWrite = null;
        await transport.SendMessageAsync(Answer(12, "after"), Token);

        Assert.Equal(12, (int)JsonNode.Parse(written.ToArray())!["id"]!);
        Assert.DoesNotContain(logs.Lines, line => line.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task Nothing_is_sent_once_the_transport_is_closed()
    {
        var output = new MemoryStream();
        var transport = new PooledStdioTransport(Silence(), output);
        await transport.DisposeAsync();

        await transport.SendMessageAsync(Answer(13, "late"), Token);

        Assert.Empty(output.ToArray());
    }

    [Fact]
    public async Task Sending_a_long_answer_allocates_nothing_the_size_of_it()
    {
        await using var transport = new PooledStdioTransport(Silence(), Stream.Null);
        var message = Answer(14, new string('x', 200_000));

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                // The output takes it at once, so the whole send runs on this thread, where it is measured.
                var send = transport.SendMessageAsync(message, CancellationToken.None);
                Assert.True(send.IsCompletedSuccessfully);
            },
            calls: 20);

        // The library's transport allocates more than the 200,000 characters here.
        Assert.True(bytes <= 1_000, $"a send allocated {bytes} bytes");
    }

    /// <summary>Output whose writes take a turn of the scheduler, and can fail or be cancelled.</summary>
    private sealed class SlowStream(Stream written) : Stream
    {
        public Exception? Fail { get; set; }

        public Action? OnWrite { get; set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            OnWrite?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail is not null)
            {
                throw Fail;
            }

            written.Write(buffer.Span);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => written.Write(buffer, offset, count);
    }
}
