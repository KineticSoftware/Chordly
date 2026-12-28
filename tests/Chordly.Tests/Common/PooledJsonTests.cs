using System.Buffers;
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
    [InlineData(10)]
    [InlineData(32 * 1024 - 2)]
    [InlineData(32 * 1024)]
    [InlineData(300_000)]
    public async Task An_answer_of_any_size_is_read_whole_however_it_arrives(int length)
    {
        var text = new string('a', length);
        using var json = await PooledJson.ReadAsync(new Trickle(Encoding.UTF8.GetBytes($"\"{text}\"")), Cancel);

        Assert.Equal(text, json!.Root.GetString());
    }

    [Fact]
    public async Task An_answer_that_is_not_json_fails()
        => await Assert.ThrowsAnyAsync<JsonException>(() => PooledJson.ReadAsync(new MemoryStream("<html>"u8.ToArray()), Cancel));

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
        var json = await PooledJson.ReadAsync(new MemoryStream("5"u8.ToArray()), Cancel);

        json!.Dispose();
        json.Dispose();

        // Given back twice, the pool would hand the same array to two users.
        var first = ArrayPool<byte>.Shared.Rent(32 * 1024);
        var second = ArrayPool<byte>.Shared.Rent(32 * 1024);
        Assert.NotSame(first, second);
        ArrayPool<byte>.Shared.Return(first);
        ArrayPool<byte>.Shared.Return(second);
    }

    /// <summary>A body that comes in small pieces, as from a network.</summary>
    private sealed class Trickle(byte[] body) : MemoryStream(body)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(buffer.Length, 1_000)], cancellationToken);
    }
}
