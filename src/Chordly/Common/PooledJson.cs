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
    // For a stream that does not know its length. HttpClient's do: it has the whole answer in memory before NetCord hands it on.
    private const int FirstBuffer = 32 * 1024;

    private readonly JsonDocument _document;
    private byte[]? _buffer;

    private PooledJson(JsonDocument document, byte[] buffer)
    {
        _document = document;
        _buffer = buffer;
    }

    /// <summary>The whole answer.</summary>
    public JsonElement Root => _document.RootElement;

    /// <summary>Reads a stream to its end and parses it.</summary>
    /// <param name="stream">The answer's body.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The JSON, or null when the body is empty (204).</returns>
    public static async Task<PooledJson?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        // Every size a buffer grows through is a new array for a thread the pool has none for, as after a pause. The byte more than
        // the answer is for the read that finds its end: a full buffer would grow.
        byte[]? buffer = ArrayPool<byte>.Shared.Rent(stream.CanSeek ? (int)(stream.Length - stream.Position) + 1 : FirstBuffer);
        try
        {
            var length = 0;
            while (await stream.ReadAsync(buffer.AsMemory(length), cancellationToken) is var read and > 0)
            {
                length += read;
                if (length == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    buffer.AsSpan().CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }
            }

            if (length > 0)
            {
                var json = new PooledJson(JsonDocument.Parse(buffer.AsMemory(0, length)), buffer);
                buffer = null;
                return json;
            }

            return null;
        }
        finally
        {
            if (buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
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
