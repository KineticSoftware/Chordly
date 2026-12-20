using Chordly.Common;

namespace Chordly.Tests.Common;

public class StringBuildersTests
{
    // Each test runs on its own thread-pool thread at most once at a time, but the cache is per thread, so every test
    // drains it first (a Rent that is never returned) to start from a known state.
    private static void Drain() => _ = StringBuilders.Rent();

    [Fact]
    public void A_returned_builder_is_reused_and_comes_back_empty()
    {
        Drain();
        var first = StringBuilders.Rent();
        first.Append("left over from a previous request");
        Assert.Equal("left over from a previous request", StringBuilders.ToStringAndReturn(first));

        var second = StringBuilders.Rent();

        Assert.Same(first, second);
        Assert.Equal(0, second.Length);
        Assert.Equal(string.Empty, second.ToString());
    }

    [Fact]
    public void A_nested_rent_gets_its_own_builder_and_neither_corrupts_the_other()
    {
        Drain();
        var outer = StringBuilders.Rent();
        outer.Append("outer-1;");

        var inner = StringBuilders.Rent();
        Assert.NotSame(outer, inner);
        inner.Append("inner");
        Assert.Equal("inner", StringBuilders.ToStringAndReturn(inner));

        // The inner builder is now cached; the outer one must be untouched by that and by its reuse.
        var reused = StringBuilders.Rent();
        Assert.Same(inner, reused);
        reused.Append("later");

        outer.Append("outer-2");
        Assert.Equal("outer-1;outer-2", StringBuilders.ToStringAndReturn(outer));
        Assert.Equal("later", reused.ToString());
    }

    [Fact]
    public void A_builder_that_grew_very_large_is_not_kept()
    {
        Drain();
        var big = StringBuilders.Rent();
        big.Append('x', 100_000);
        Assert.Equal(100_000, StringBuilders.ToStringAndReturn(big).Length);

        var next = StringBuilders.Rent();

        Assert.NotSame(big, next);
        Assert.True(next.Capacity < 32 * 1024, $"a fresh builder was expected, capacity {next.Capacity}");
    }

    [Fact]
    public void A_builder_at_the_size_limit_is_still_kept()
    {
        Drain();
        var sb = StringBuilders.Rent();
        sb.Append('x', 20_000);
        Assert.True(sb.Capacity <= 32 * 1024, $"test assumption: capacity {sb.Capacity}");
        _ = StringBuilders.ToStringAndReturn(sb);

        Assert.Same(sb, StringBuilders.Rent());
    }

    [Fact]
    public void A_builder_that_is_never_returned_does_not_break_the_next_rent()
    {
        Drain();
        var abandoned = StringBuilders.Rent();
        abandoned.Append("an exception happened here");

        var next = StringBuilders.Rent();

        Assert.NotSame(abandoned, next);
        Assert.Equal(0, next.Length);
    }

    [Fact]
    public void List_text_keeps_the_original_order_among_equal_positions()
    {
        var items = new[] { ("a", 2), ("b", 1), ("c", 2), ("d", 1), ("e", 2) };

        Assert.Equal(["b", "d", "a", "c", "e"], ListText.Ordered(items, static i => i.Item2).Select(static i => i.Item1));
        Assert.Equal(["a", "c", "e", "b", "d"], ListText.Ordered(items, static i => i.Item2, descending: true).Select(static i => i.Item1));
    }

    [Fact]
    public void List_text_orders_the_extreme_int_values_in_both_directions()
    {
        var items = new[] { ("max", int.MaxValue), ("zero", 0), ("min", int.MinValue), ("neg", -1), ("min2", int.MinValue) };

        Assert.Equal(["min", "min2", "neg", "zero", "max"], ListText.Ordered(items, static i => i.Item2).Select(static i => i.Item1));
        Assert.Equal(["max", "zero", "neg", "min", "min2"], ListText.Ordered(items, static i => i.Item2, descending: true).Select(static i => i.Item1));
    }

    [Fact]
    public void List_text_handles_an_empty_list_and_leaves_the_input_alone()
    {
        Assert.Empty(ListText.Ordered(Array.Empty<int>(), static i => i));

        var items = new[] { 3, 1, 2 };
        _ = ListText.Ordered(items, static i => i);
        Assert.Equal([3, 1, 2], items);
    }
}
