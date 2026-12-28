using System.Text;
using Chordly.Common;
using Chordly.Tests.Support;

namespace Chordly.Tests.Common;

public class StringBuilderPoolTests
{
    private readonly StringBuilderPool _pool = new(maxKept: 2, maxCapacity: 100_000);

    [Fact]
    public void A_returned_builder_is_reused_and_comes_back_empty()
    {
        var first = _pool.Rent();
        first.Append("left over from a previous request");
        Assert.Equal("left over from a previous request", _pool.ToStringAndReturn(first));

        var second = _pool.Rent();

        Assert.Same(first, second);
        Assert.Equal(0, second.Length);
        Assert.Equal(string.Empty, second.ToString());
    }

    [Fact]
    public void A_builder_given_back_without_its_text_is_reused_empty()
    {
        var sb = _pool.Rent().Append("a search that failed");

        _pool.Return(sb);

        Assert.Same(sb, _pool.Rent());
        Assert.Equal(0, sb.Length);
    }

    [Fact]
    public void A_first_line_known_only_at_the_end_costs_no_second_buffer()
    {
        var letters = new string('x', 40_000);
        var text = string.Empty;

        var bytes = AllocationMeter.PerCall(() => text = _pool.ToStringAndReturn(_pool.Rent().Append(letters), "40000 letters: "));

        Assert.Equal("40000 letters: " + letters, text);
        Assert.True(bytes <= (text.Length * sizeof(char)) + 64, $"a text of {text.Length} characters allocated {bytes} bytes per call");
    }

    [Fact]
    public void A_builder_returned_on_a_thread_that_has_ended_is_used_by_another()
    {
        StringBuilder? first = null;
        var thread = new Thread(() =>
        {
            first = _pool.Rent();
            _pool.ToStringAndReturn(first);
        });
        thread.Start();
        thread.Join();

        Assert.Same(first, _pool.Rent());
    }

    [Fact]
    public void A_builder_in_use_is_not_handed_out_again()
    {
        var first = _pool.Rent();
        var second = _pool.Rent();
        Assert.NotSame(first, second);
        _pool.ToStringAndReturn(first);
        _pool.ToStringAndReturn(second);

        StringBuilder[] rented = [_pool.Rent(), _pool.Rent(), _pool.Rent()];

        Assert.Equal(3, rented.Distinct().Count());
        Assert.Contains(first, rented);
        Assert.Contains(second, rented);
    }

    [Fact]
    public void No_more_builders_are_kept_than_allowed()
    {
        StringBuilder[] first = [_pool.Rent(), _pool.Rent(), _pool.Rent()];
        foreach (var sb in first)
        {
            _pool.ToStringAndReturn(sb);
        }

        StringBuilder[] second = [_pool.Rent(), _pool.Rent(), _pool.Rent()];

        Assert.Equal(2, second.Intersect(first).Count());
    }

    [Theory]
    [InlineData(100_000, true)]
    [InlineData(100_001, false)]
    public void A_builder_is_kept_up_to_the_largest_capacity(int capacity, bool kept)
    {
        var sb = _pool.Rent();
        sb.Capacity = capacity;
        _pool.ToStringAndReturn(sb);

        Assert.Equal(kept, ReferenceEquals(sb, _pool.Rent()));
    }

    [Fact]
    public void A_builder_that_grew_too_large_still_gives_its_whole_text()
    {
        var sb = _pool.Rent();
        sb.Append('x', 200_000);

        Assert.Equal(200_000, _pool.ToStringAndReturn(sb).Length);
        Assert.NotSame(sb, _pool.Rent());
    }

    [Fact]
    public void A_builder_that_is_never_returned_does_not_break_the_next_rent()
    {
        var abandoned = _pool.Rent();
        abandoned.Append("an exception happened here");

        var next = _pool.Rent();

        Assert.NotSame(abandoned, next);
        Assert.Equal(0, next.Length);
    }

    [Fact]
    public async Task Many_threads_at_once_never_write_into_each_others_text()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            var letter = (char)('a' + worker);
            for (var i = 1; i <= 2_000; i++)
            {
                var sb = _pool.Rent();
                for (var j = 0; j < 20; j++)
                {
                    sb.Append(letter);
                }

                Assert.Equal(new string(letter, 20), _pool.ToStringAndReturn(sb));
            }
        }, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void A_long_text_allocates_only_itself()
    {
        const int length = 40_000;
        var line = new string('x', 500);

        var bytes = AllocationMeter.PerCall(() =>
        {
            var sb = _pool.Rent();
            while (sb.Length < length)
            {
                sb.Append(line);
            }

            _ = _pool.ToStringAndReturn(sb);
        });

        Assert.True(bytes <= (length * sizeof(char)) + 64, $"a text of {length} characters allocated {bytes} bytes per call");
    }
}
