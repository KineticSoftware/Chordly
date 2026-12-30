using System.Buffers;
using Chordly.Hosting.Stdio;

namespace Chordly.Tests.Hosting.Stdio;

public class PooledBufferWriterTests
{
    [Fact]
    public void What_is_written_is_kept_as_the_array_is_exchanged_for_larger_ones()
    {
        var writer = new PooledBufferWriter();
        var expected = Enumerable.Range(0, 100_000).Select(i => (byte)(i % 251)).ToArray();

        foreach (var piece in expected.Chunk(7_000))
        {
            writer.Write(piece);
        }

        Assert.Equal(expected, writer.WrittenMemory.ToArray());
        writer.Release();
    }

    [Fact]
    public void Room_is_at_least_what_is_asked_for_and_never_empty()
    {
        var writer = new PooledBufferWriter();

        Assert.NotEqual(0, writer.GetSpan().Length);
        Assert.True(writer.GetMemory(300_000).Length >= 300_000);
        writer.Release();
    }

    [Fact]
    public void Released_it_holds_nothing_and_can_be_written_again()
    {
        var writer = new PooledBufferWriter();
        writer.Release();
        writer.Write("first"u8);
        writer.Release();

        Assert.Equal(0, writer.WrittenMemory.Length);
        writer.Write("second"u8);
        Assert.Equal("second"u8.ToArray(), writer.WrittenMemory.ToArray());
        writer.Release();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void It_cannot_be_moved_back_or_past_its_room(int count)
    {
        var writer = new PooledBufferWriter();
        writer.GetSpan(10);

        Assert.Throws<ArgumentOutOfRangeException>(() => writer.Advance(count));
        writer.Release();
    }
}
