using System.Buffers;
using System.Runtime.InteropServices;
using Chordly.Common;

namespace Chordly.Tests.Common;

public class PooledStreamTests
{
    /// <summary>More than the first buffer, so that the answer is read through several.</summary>
    private const int Long = 100_000;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1, true)]
    [InlineData(32 * 1024, true)]
    [InlineData(32 * 1024, false)]
    [InlineData(Long, true)]
    [InlineData(Long, false)]
    public async Task Gives_the_bytes_it_was_read_from(int length, bool lengthKnown)
    {
        var bytes = Bytes(length);
        await using var stream = await PooledStream.ReadAsync(new MemoryStream(bytes), lengthKnown ? length : null, Cancel);

        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, Cancel);

        Assert.Equal(bytes, copy.ToArray());
    }

    [Theory]
    [InlineData(5)]
    [InlineData(20_000)]
    public async Task A_wrong_length_does_not_cut_the_answer(long said)
    {
        var bytes = Bytes(10_000);
        await using var stream = await PooledStream.ReadAsync(new MemoryStream(bytes), said, Cancel);

        Assert.Equal(bytes, stream.Take().ToArray());
    }

    [Fact]
    public async Task Every_way_to_read_goes_on_where_the_last_one_stopped()
    {
        await using var stream = await PooledStream.ReadAsync(new MemoryStream("abcdefghi"u8.ToArray()), null, Cancel);
        var part = new byte[4];

        Assert.Equal(2, stream.Read(part.AsSpan(0, 2)));
        Assert.Equal("ab"u8, part.AsSpan(0, 2));
        Assert.Equal(2, stream.Read(part, 1, 2));
        Assert.Equal("cd"u8, part.AsSpan(1, 2));
        Assert.Equal(2, await stream.ReadAsync(part.AsMemory(0, 2), Cancel));
        Assert.Equal("ef"u8, part.AsSpan(0, 2));
#pragma warning disable CA1835 // The older overload is what is tested.
        Assert.Equal(2, await stream.ReadAsync(part, 2, 2, Cancel));
#pragma warning restore CA1835
        Assert.Equal("gh"u8, part.AsSpan(2, 2));
        Assert.Equal("i"u8, stream.Take());
        Assert.Equal(0, stream.Read(part));
    }

    [Fact]
    public async Task The_memory_is_given_back_with_the_last_byte_read()
    {
        var source = new Source(Bytes(Long));
        var stream = await PooledStream.ReadAsync(source, Long, Cancel);
        var sink = new byte[Long];

        stream.ReadExactly(sink, 0, Long - 1);
        Assert.False(IsInPool(source.Array!));
        Assert.Equal(1, stream.Read(sink));
        Assert.True(IsInPool(source.Array!));

        // Nothing is given back a second time.
        await stream.DisposeAsync();
        AssertInPoolOnce(source.Array!);
    }

    [Fact]
    public async Task Disposing_gives_back_what_was_not_read()
    {
        var source = new Source(Bytes(Long));
        var stream = await PooledStream.ReadAsync(source, Long, Cancel);
        Assert.Equal(10, stream.Read(new byte[10]));

        await stream.DisposeAsync();
        await stream.DisposeAsync();

        AssertInPoolOnce(source.Array!);

        // An end here would pass a part off as the whole.
        Assert.Throws<ObjectDisposedException>(() => stream.Read(new byte[10]));
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task Memory_that_was_taken_is_not_given_back()
    {
        var source = new Source(Bytes(Long));
        var stream = await PooledStream.ReadAsync(source, Long, Cancel);

        var taken = stream.Take();
        await stream.DisposeAsync();

        Assert.Same(source.Array, taken.Array);
        Assert.False(IsInPool(source.Array!));
        Assert.Null(stream.Take().Array);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(null)]
    public async Task An_empty_answer_has_an_end_and_no_memory(long? length)
    {
        var source = new Source([]);
        await using var stream = await PooledStream.ReadAsync(source, length, Cancel);

        Assert.True(IsInPool(source.Array!));
        Assert.Null(stream.Take().Array);
        Assert.Equal(0, stream.Read(new byte[10]));
    }

    [Fact]
    public async Task The_memory_is_given_back_when_the_answer_breaks_off()
    {
        var source = new Source(Bytes(Long)) { Fails = true };

        await Assert.ThrowsAsync<IOException>(() => PooledStream.ReadAsync(source, Long, Cancel));

        Assert.True(IsInPool(source.Array!));
    }

    [Fact]
    public async Task A_cancelled_read_takes_nothing()
    {
        await using var stream = await PooledStream.ReadAsync(new MemoryStream("abc"u8.ToArray()), null, Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.ReadAsync(new byte[3], new CancellationToken(canceled: true)).AsTask());

        Assert.Equal("abc"u8, stream.Take());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public async Task The_length_is_that_of_the_whole_answer(int length)
    {
        await using var stream = await PooledStream.ReadAsync(new MemoryStream(Bytes(length)), null, Cancel);
        Assert.Equal(length, stream.Length);

        Assert.Equal(length, stream.Read(new byte[20]));
        Assert.Equal(length, stream.Length);
    }

    [Fact]
    public async Task It_can_only_be_read_from_start_to_end()
    {
        await using var stream = await PooledStream.ReadAsync(new MemoryStream("abc"u8.ToArray()), null, Cancel);
        stream.Flush();

        Assert.True(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.False(stream.CanWrite);
        Assert.Throws<NotSupportedException>(() => stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<NotSupportedException>(() => stream.Write([1], 0, 1));
    }

    /// <summary>Bytes that differ by place: lost ones could otherwise be read from what an earlier answer left in the pool's array.</summary>
    /// <param name="length">How many.</param>
    /// <returns>The bytes.</returns>
    private static byte[] Bytes(int length)
    {
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Whether an array was given back: the pool hands a thread the one it gave back last.</summary>
    /// <param name="array">The array.</param>
    /// <returns>True when the pool has it, and it stays there.</returns>
    private static bool IsInPool(byte[] array)
    {
        var next = ArrayPool<byte>.Shared.Rent(array.Length);
        ArrayPool<byte>.Shared.Return(next);
        return ReferenceEquals(array, next);
    }

    /// <summary>Checks that an array was given back once. Twice, the pool would hand it to two users.</summary>
    /// <param name="array">The array.</param>
    private static void AssertInPoolOnce(byte[] array)
    {
        var first = ArrayPool<byte>.Shared.Rent(array.Length);
        var second = ArrayPool<byte>.Shared.Rent(array.Length);
        Assert.Same(array, first);
        Assert.NotSame(first, second);
        ArrayPool<byte>.Shared.Return(second);
        ArrayPool<byte>.Shared.Return(first);
    }

    /// <summary>A body that notes the array it was read into.</summary>
    /// <param name="bytes">The body.</param>
    private sealed class Source(byte[] bytes) : MemoryStream(bytes)
    {
        public byte[]? Array { get; private set; }

        /// <summary>Breaks off after the first read, as a lost connection does.</summary>
        public bool Fails { get; init; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Fails && Position > 0)
            {
                throw new IOException("The connection was lost.");
            }

            MemoryMarshal.TryGetArray<byte>(buffer, out var part);
            Array = part.Array;
            return base.ReadAsync(Fails ? buffer[..100] : buffer, cancellationToken);
        }
    }
}
