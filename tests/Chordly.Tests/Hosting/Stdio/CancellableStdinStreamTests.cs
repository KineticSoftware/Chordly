using System.IO.Pipelines;
using Chordly.Hosting.Stdio;

namespace Chordly.Tests.Hosting.Stdio;

public class CancellableStdinStreamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_are_those_of_the_input()
    {
        var stream = new CancellableStdinStream(new MemoryStream("abcdef"u8.ToArray()));
        var first = new byte[3];
        var second = new byte[3];

        Assert.Equal(3, await stream.ReadAsync(first.AsMemory(), Token));
#pragma warning disable CA1835 // the overload with an array is one the stream must carry too
        Assert.Equal(3, await stream.ReadAsync(second, 0, 3, Token));
#pragma warning restore CA1835

        Assert.Equal("abc"u8.ToArray(), first);
        Assert.Equal("def"u8.ToArray(), second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancelled_read_ends_although_the_input_never_answers(bool array)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var stream = new CancellableStdinStream(new DeafStream());
        var buffer = new byte[8];

#pragma warning disable CA1835
        var read = array ? stream.ReadAsync(buffer, 0, 8, cancel.Token) : stream.ReadAsync(buffer.AsMemory(), cancel.Token).AsTask();
#pragma warning restore CA1835
        Assert.False(read.IsCompleted);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(10), Token));
    }

    [Fact]
    public void It_is_for_reading_only()
    {
        var stream = new CancellableStdinStream(Stream.Null);
        stream.Flush();

        Assert.True(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.False(stream.CanWrite);
        Assert.Throws<NotSupportedException>(() => stream.Length);
        Assert.Throws<NotSupportedException>(() => stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream.Read(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
        Assert.Throws<NotSupportedException>(() => stream.Write(new byte[1], 0, 1));
    }

    [Fact]
    public void Closing_it_closes_the_input()
    {
        var input = new MemoryStream();

        new CancellableStdinStream(input).Dispose();

        Assert.False(input.CanRead);
    }

    /// <summary>Input like a console's: it does not listen to the token, and here nothing is ever typed.</summary>
    private sealed class DeafStream : Stream
    {
        private readonly Stream _pipe = new Pipe().Reader.AsStream();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _pipe.ReadAsync(buffer, offset, count, CancellationToken.None);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _pipe.ReadAsync(buffer, CancellationToken.None);

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
