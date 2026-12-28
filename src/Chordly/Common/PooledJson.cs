using System.Buffers;
using System.Text.Json;

namespace Chordly.Common;

/// <summary>
/// A JSON answer read into pooled memory, for answers too large to turn into objects on every call. Its elements point into that
/// memory, so they can be used only until this is disposed. <see cref="JsonDocument"/> pools the memory of a stream too, but it fails
/// on an empty one, which Discord sends with a 204.
/// </summary>
internal sealed class PooledJson : IDisposable
{
    private readonly JsonDocument _document;
    private byte[]? _buffer;

    private PooledJson(JsonDocument document, byte[] buffer)
    {
        _document = document;
        _buffer = buffer;
    }

    /// <summary>The whole answer.</summary>
    public JsonElement Root => _document.RootElement;

    /// <summary>Reads a stream to its end and parses it. What <see cref="PooledRequestHandler"/> has read is taken over, not copied.</summary>
    /// <param name="stream">The answer's body.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The JSON, or null when the body is empty (204).</returns>
    public static async Task<PooledJson?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var body = stream as PooledStream ?? await PooledStream.ReadAsync(stream, stream.CanSeek ? stream.Length : null, cancellationToken);
        var answer = body.Take();
        if (answer.Array is not { } buffer)
        {
            return null;
        }

        try
        {
            return new PooledJson(JsonDocument.Parse(answer.AsMemory()), buffer);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }

    /// <summary>Gives the memory back. The document goes first: after that its elements refuse to be read.</summary>
    public void Dispose()
    {
        _document.Dispose();
        if (Interlocked.Exchange(ref _buffer, null) is { } buffer)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
