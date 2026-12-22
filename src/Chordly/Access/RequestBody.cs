using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Chordly.Access;

/// <summary>
/// A request's JSON body, written into a borrowed buffer so that looking at it allocates nothing that grows with it (R-421). The
/// request writes it out again when it is sent: buffering it in the content instead would keep a copy of the whole body.
/// </summary>
internal sealed class RequestBody : Stream
{
    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(1024);

    private int _length;

    /// <inheritdoc />
    public override bool CanRead => false;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => true;

    /// <inheritdoc />
    public override long Length => _length;

    /// <inheritdoc />
    public override long Position
    {
        get => _length;
        set => throw new NotSupportedException();
    }

    /// <summary>Reads a request's body.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The body, to be disposed; or null when the request has none that is JSON.</returns>
    public static async Task<RequestBody?> ReadAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Only JSON is read. It can be written again, which a file's stream cannot.
        if (request.Content is not { Headers.ContentType.MediaType: "application/json" } content)
        {
            return null;
        }

        var body = new RequestBody();
        await content.CopyToAsync(body, cancellationToken);
        return body;
    }

    /// <summary>Finds an ID in a property of the body. A property given twice counts the last time, as Discord reads it.</summary>
    /// <param name="within">The property that holds an object to look in, or null to look at the top.</param>
    /// <param name="name">The property with the ID, as text or a number.</param>
    /// <param name="id">The ID, or null when there is none.</param>
    /// <returns>False when the body is not JSON.</returns>
    public bool TryFindId(string? within, string name, out ulong? id)
    {
        id = null;
        var depth = within is null ? 1 : 2;
        var inside = within is null;
        var reader = new Utf8JsonReader(_buffer.AsSpan(0, _length));
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (within is not null && reader.CurrentDepth == 1)
                {
                    inside = reader.ValueTextEquals(within);
                    if (inside)
                    {
                        id = null;
                    }
                }
                else if (inside && reader.CurrentDepth == depth && reader.ValueTextEquals(name))
                {
                    reader.Read();
                    id = ReadId(ref reader);
                    reader.Skip();
                }
            }

            return true;
        }
        catch (JsonException)
        {
            id = null;
            return false;
        }
    }

    /// <inheritdoc />
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (_length + buffer.Length > _buffer.Length)
        {
            var larger = ArrayPool<byte>.Shared.Rent(Math.Max(_length + buffer.Length, _buffer.Length * 2));
            _buffer.AsSpan(0, _length).CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = larger;
        }

        buffer.CopyTo(_buffer.AsSpan(_length));
        _length += buffer.Length;
    }

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <inheritdoc />
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Write(buffer.AsSpan(offset, count));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing && _buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = [];
            _length = 0;
        }

        base.Dispose(disposing);
    }

    /// <summary>The ID a value holds.</summary>
    /// <param name="reader">The reader, on the value.</param>
    /// <returns>The ID, or null when the value is not one.</returns>
    private static ulong? ReadId(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            return reader.TryGetUInt64(out var number) ? number : null;
        }

        // Long enough for any ID, even one written with escapes.
        Span<char> text = stackalloc char[128];
        if (reader.TokenType != JsonTokenType.String || reader.ValueSpan.Length > text.Length)
        {
            return null;
        }

        return ulong.TryParse(text[..reader.CopyString(text)], out var id) ? id : null;
    }
}
