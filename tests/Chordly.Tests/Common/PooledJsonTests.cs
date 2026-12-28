using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Chordly.Common;

namespace Chordly.Tests.Common;

public class PooledJsonTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_empty_body_is_no_answer()
        => Assert.Null(await PooledJson.ReadAsync(Stream.Null, Cancel));

    [Theory]
    [InlineData(10, true)]
    [InlineData(10, false)]
    [InlineData(32 * 1024 - 2, true)]
    [InlineData(32 * 1024 - 2, false)]
    [InlineData(32 * 1024, true)]
    [InlineData(32 * 1024, false)]
    [InlineData(300_000, true)]
    [InlineData(300_000, false)]
    public async Task An_answer_of_any_size_is_read_whole_however_it_arrives(int length, bool lengthKnown)
    {
        // The letters differ by place and between the two cases: a part that was lost could otherwise be read from what an earlier
        // answer left in the pool's array.
        var text = string.Create(length, lengthKnown ? 0 : 7, static (letters, first) =>
        {
            for (var i = 0; i < letters.Length; i++)
            {
                letters[i] = (char)('a' + (i + first) % 23);
            }
        });
        using var json = await PooledJson.ReadAsync(new Body($"\"{text}\"", lengthKnown, most: 1_000), Cancel);

        Assert.Equal(text, json!.Root.GetString());
    }

    [Theory]
    [InlineData(100)]
    [InlineData(32 * 1024)]
    [InlineData(300_000)]
    public async Task An_answer_of_known_length_is_read_into_one_buffer(int length)
    {
        var body = new Body($"\"{new string('a', length - 2)}\"", lengthKnown: true);
        using var json = await PooledJson.ReadAsync(body, Cancel);

        // The second read finds the end, and gets what the first left of the same buffer.
        Assert.Equal(2, body.Offered.Count);
        Assert.InRange(body.Offered[0], length + 1, int.MaxValue);
        Assert.Equal(body.Offered[0] - length, body.Offered[1]);
    }

    [Fact]
    public async Task An_empty_body_of_unknown_length_is_no_answer()
        => Assert.Null(await PooledJson.ReadAsync(new Body("", lengthKnown: false), Cancel));

    [Fact]
    public async Task An_answer_that_is_not_json_fails()
        => await Assert.ThrowsAnyAsync<JsonException>(() => PooledJson.ReadAsync(new MemoryStream("<html>"u8.ToArray()), Cancel));

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    public async Task The_memory_is_given_back_when_there_is_no_answer(string text)
    {
        var body = new Body(text, lengthKnown: true);
        await Record.ExceptionAsync(() => PooledJson.ReadAsync(body, Cancel));

        // The pool hands a thread the array it gave back last.
        var next = ArrayPool<byte>.Shared.Rent(body.Array!.Length);
        Assert.Same(body.Array, next);
        ArrayPool<byte>.Shared.Return(next);
    }

    [Fact]
    public async Task An_answer_already_in_pooled_memory_is_taken_over_and_not_copied()
    {
        const int Length = 40_000;
        var body = new Body($"\"{new string('a', Length - 2)}\"", lengthKnown: true);
        await using var answer = await PooledStream.ReadAsync(body, Length, Cancel);

        using var json = await PooledJson.ReadAsync(answer, Cancel);

        // A copy would have given the array back by now, and the pool hands a thread the one it gave back last.
        var next = ArrayPool<byte>.Shared.Rent(Length);
        Assert.NotSame(body.Array, next);
        ArrayPool<byte>.Shared.Return(next);
        Assert.Equal(Length - 2, json!.Root.GetString()!.Length);
    }

    [Fact]
    public async Task Elements_cannot_be_read_once_the_memory_is_given_back()
    {
        var json = await PooledJson.ReadAsync(new MemoryStream("""{"id":"5"}"""u8.ToArray()), Cancel);
        var id = json!.Root.GetProperty("id");

        json.Dispose();

        Assert.Throws<ObjectDisposedException>(() => id.GetString());
    }

    [Fact]
    public async Task Disposing_twice_gives_the_memory_back_once()
    {
        const int Length = 40_000;
        var json = await PooledJson.ReadAsync(new Body($"\"{new string('a', Length - 2)}\"", lengthKnown: true), Cancel);

        json!.Dispose();
        json.Dispose();

        // Given back twice, the pool would hand the same array to two users. It keeps arrays by size, so these ask for the same size.
        var first = ArrayPool<byte>.Shared.Rent(Length);
        var second = ArrayPool<byte>.Shared.Rent(Length);
        Assert.NotSame(first, second);
        ArrayPool<byte>.Shared.Return(first);
        ArrayPool<byte>.Shared.Return(second);
    }

    /// <summary>An answer's body that notes how much room each read was given.</summary>
    /// <param name="text">The body.</param>
    /// <param name="lengthKnown">True as from HttpClient, which has read it all; false as straight from a network.</param>
    /// <param name="most">The most bytes one read gives, as from a network.</param>
    private sealed class Body(string text, bool lengthKnown, int most = int.MaxValue) : MemoryStream(Encoding.UTF8.GetBytes(text))
    {
        public List<int> Offered { get; } = [];

        /// <summary>The array of the last read.</summary>
        public byte[]? Array { get; private set; }

        public override bool CanSeek => lengthKnown;

        public override long Length => lengthKnown ? base.Length : throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Offered.Add(buffer.Length);
            Array = MemoryMarshal.TryGetArray<byte>(buffer, out var part) ? part.Array : null;
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, most)], cancellationToken);
        }
    }
}
