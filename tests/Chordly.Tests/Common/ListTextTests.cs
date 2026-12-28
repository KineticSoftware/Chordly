using System.Text;
using Chordly.Common;

namespace Chordly.Tests.Common;

/// <summary>List text helpers.</summary>
public class ListTextTests
{
    [Fact]
    public void A_list_number_is_written_as_plain_digits()
        => Assert.Equal("5", ListText.Number(5));

    [Fact]
    public void A_list_can_be_added_to_text_that_is_already_there()
    {
        var sb = new StringBuilder("Before.\n");

        ListText.Append(sb, "things", 2, ["a", "b"], static (builder, item) => builder.Append(item));

        Assert.Equal("Before.\nRetrieved 2 things:\na\nb", sb.ToString());
        Assert.Equal("Retrieved 2 things:\na\nb", ListText.Build("things", 2, ["a", "b"], static (builder, item) => builder.Append(item)));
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
