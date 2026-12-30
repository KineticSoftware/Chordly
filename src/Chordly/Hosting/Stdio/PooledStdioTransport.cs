using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Chordly.Hosting.Stdio;

/// <summary>
/// The MCP library's stdio transport, sending each message from a pooled array. The library makes a new array the size of every
/// message, which for a long answer is as much again as its text. Reading is the library's own, and the bytes sent are the same.
/// </summary>
/// <param name="input">Where the client's messages come from.</param>
/// <param name="output">Where messages to the client go.</param>
/// <param name="serverName">The server's name, for the logs.</param>
/// <param name="loggerFactory">Makes the transport's logger, or null to log nothing.</param>
internal sealed partial class PooledStdioTransport(Stream input, Stream output, string? serverName = null, ILoggerFactory? loggerFactory = null)
    : StreamServerTransport(input, output, serverName, loggerFactory)
{
    private static readonly JsonTypeInfo<JsonRpcMessage> s_message
        = (JsonTypeInfo<JsonRpcMessage>)McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(JsonRpcMessage));

    // All set before the base class starts reading, which may answer a message it cannot parse at once.
    private readonly Stream _output = output;
    private readonly ILogger _logger = loggerFactory?.CreateLogger<PooledStdioTransport>() ?? (ILogger)NullLogger.Instance;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly PooledBufferWriter _buffer = new();

    /// <summary>Made for the first message and used for every one after it, under the lock.</summary>
    private Utf8JsonWriter? _writer;

    /// <summary>Sends one message as a line of JSON. Messages sent at the same time go one after another.</summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>A task that ends when the message is flushed.</returns>
    public override async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            return;
        }

        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            // As deep as the library's serializer goes; a writer on its own would go much further.
            _writer ??= new Utf8JsonWriter(_buffer, new JsonWriterOptions { MaxDepth = 64 });
            _writer.Reset(_buffer);
            JsonSerializer.Serialize(_writer, message, s_message);
            if (_logger.IsEnabled(LogLevel.Trace))
            {
                var sent = Encoding.UTF8.GetString(_buffer.WrittenMemory.Span);
                Sending(_logger, sent);
            }

            _buffer.Write("\n"u8);
            await _output.WriteAsync(_buffer.WrittenMemory, cancellationToken);
            await _output.FlushAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SendFailed(_logger, (message as JsonRpcMessageWithId)?.Id, ex);
            throw new IOException("Failed to send message.", ex);
        }
        finally
        {
            _buffer.Release();
            _sendLock.Release();
        }
    }

    [LoggerMessage(EventId = 30, Level = LogLevel.Trace, Message = "Sending message: {Message}")]
    private static partial void Sending(ILogger logger, string message);

    [LoggerMessage(EventId = 31, Level = LogLevel.Error, Message = "Sending the message with ID {MessageId} failed")]
    private static partial void SendFailed(ILogger logger, RequestId? messageId, Exception exception);
}
