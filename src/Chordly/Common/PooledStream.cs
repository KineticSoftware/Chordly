using System.Buffers;

namespace Chordly.Common;

/// <summary>
/// An answer that has arrived whole, in pooled memory, to be read once from start to end. The memory is given back with the last byte
/// read, or when the stream is disposed. NetCord leaves alone an answer it does not need, and that one goes to the garbage collector.
/// </summary>
internal sealed class PooledStream : Stream
{
    /// <summary>The first buffer for an answer that does not say how long it is, as Discord's long ones do not.</summary>
    private const int FirstBuffer = 32 * 1024;

    private byte[]? _buffer;
    private int _position;
    private readonly int _end;
    private bool _disposed;

    private PooledStream(byte[] buffer, int length)
    {
        (_buffer, _end) = (buffer, length);
        if (length == 0)
        {
            Release();
        }
    }

    /// <inheritdoc />
    public override bool CanRead => !_disposed;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <summary>The length of the whole answer. NetCord asks for it where an answer may be empty.</summary>
    public override long Length => _end;

    /// <inheritdoc />
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Reads a stream to its end.</summary>
    /// <param name="source">The stream.</param>
    /// <param name="length">How long it says it is, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What it held.</returns>
    public static async Task<PooledStream> ReadAsync(Stream source, long? length, CancellationToken cancellationToken)
    {
        // Every size a buffer grows through is a new array for a thread the pool has none for, as after a pause. The byte more than
        // the answer is for the read that finds its end: a full buffer would grow.
        var buffer = ArrayPool<byte>.Shared.Rent(length is { } known && known < Array.MaxLength ? (int)known + 1 : FirstBuffer);
        try
        {
            var total = 0;
            while (await source.ReadAsync(buffer.AsMemory(total), cancellationToken) is var read and > 0)
            {
                total += read;
                if (total == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    buffer.AsSpan().CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }
            }

            return new PooledStream(buffer, total);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }

    /// <summary>Hands over what has not been read yet. The caller gives the array back to the pool.</summary>
    /// <returns>The bytes, or an empty segment without an array when nothing is left.</returns>
    public ArraySegment<byte> Take()
        => Interlocked.Exchange(ref _buffer, null) is { } buffer ? new ArraySegment<byte>(buffer, _position, _end - _position) : default;

    /// <inheritdoc />
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_buffer is not { } bytes)
        {
            return 0;
        }

        var count = Math.Min(buffer.Length, _end - _position);
        bytes.AsSpan(_position, count).CopyTo(buffer);
        _position += count;
        if (_position == _end)
        {
            Release();
        }

        return count;
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc />
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<int>(cancellationToken) : new ValueTask<int>(Read(buffer.Span));

    /// <inheritdoc />
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <inheritdoc />
    public override void Flush()
    {
    }

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        Release();
        base.Dispose(disposing);
    }

    /// <summary>Gives the memory back, once.</summary>
    private void Release()
    {
        if (Interlocked.Exchange(ref _buffer, null) is { } buffer)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
