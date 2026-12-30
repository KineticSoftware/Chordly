using System.Buffers;

namespace Chordly.Hosting.Stdio;

/// <summary>
/// Bytes written into an array from the shared pool, which is exchanged for a larger one as it fills. <see cref="Release"/> gives the
/// array back, so one long answer does not stay in memory.
/// </summary>
internal sealed class PooledBufferWriter : IBufferWriter<byte>
{
    /// <summary>The first array, which holds most answers.</summary>
    private const int FirstSize = 16 * 1024;

    private byte[] _buffer = [];
    private int _written;

    /// <summary>What has been written, until the next write or release.</summary>
    public ReadOnlyMemory<byte> WrittenMemory => _buffer.AsMemory(0, _written);

    /// <summary>Takes the bytes just put in <see cref="GetMemory"/> or <see cref="GetSpan"/> as written.</summary>
    /// <param name="count">How many bytes.</param>
    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)count, (uint)(_buffer.Length - _written), nameof(count));
        _written += count;
    }

    /// <summary>Room after what is written.</summary>
    /// <param name="sizeHint">The least room wanted; 0 for any.</param>
    /// <returns>The room.</returns>
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        MakeRoom(sizeHint);
        return _buffer.AsMemory(_written);
    }

    /// <summary>Room after what is written.</summary>
    /// <param name="sizeHint">The least room wanted; 0 for any.</param>
    /// <returns>The room.</returns>
    public Span<byte> GetSpan(int sizeHint = 0)
    {
        MakeRoom(sizeHint);
        return _buffer.AsSpan(_written);
    }

    /// <summary>Forgets what was written and gives the array back to the pool.</summary>
    public void Release()
    {
        Return();
        _buffer = [];
        _written = 0;
    }

    /// <summary>Exchanges the array for a larger one when less than the wanted room is left.</summary>
    /// <param name="sizeHint">The least room wanted; 0 for any.</param>
    private void MakeRoom(int sizeHint)
    {
        var wanted = Math.Max(sizeHint, 1);
        if (_buffer.Length - _written >= wanted)
        {
            return;
        }

        // At least double, so a long answer written in small pieces is not copied again for each.
        var larger = ArrayPool<byte>.Shared.Rent(Math.Max(checked(_written + wanted), Math.Max(FirstSize, _buffer.Length * 2)));
        _buffer.AsSpan(0, _written).CopyTo(larger);
        Return();
        _buffer = larger;
    }

    /// <summary>Gives the array back to the pool, unless there is none.</summary>
    private void Return()
    {
        if (_buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
        }
    }
}
