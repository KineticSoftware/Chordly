using Chordly.Access;
using Chordly.Common;
using Chordly.Tests.Support;

namespace Chordly.Tests.Common;

/// <summary>Allocation budgets for reading tool arguments, which happens on every tool call (R-071).</summary>
public class ArgumentAllocationTests
{
    [Fact]
    public void Parsing_ids_and_bitfields_does_not_allocate()
    {
        var bytes = AllocationMeter.PerHotCall(() =>
        {
            Assert.True(SnowflakeParser.TryParse(" 123456789012345678 ", out _));
            Assert.NotNull(PermissionNames.ParseRaw(" 1024 ", "p"));
        });
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Matching_a_choice_word_does_not_allocate()
    {
        // Was 248 bytes per call: a string per choice, built by Replace and ToLowerInvariant.
        var picked = 0;
        Assert.Equal(0, AllocationMeter.PerHotCall(() => picked = ToolArguments.Choice("last_message_time", "sortBy", ("relevance", 1), ("creation_time", 2), ("last_message_time", 3), ("archive_time", 4))));
        Assert.Equal(3, picked);
    }

    [Fact]
    public void Walking_a_comma_separated_list_allocates_nothing()
    {
        var total = 0;
        Assert.Equal(0, AllocationMeter.PerHotCall(() =>
        {
            total = 0;
            foreach (var word in ToolArguments.EnumerateWords("servers, application ,, extra"))
            {
                total += word.Length;
            }
        }));
        Assert.Equal(7 + 11 + 5, total);
    }

    [Fact]
    public void Reading_a_list_of_ids_allocates_only_the_result()
    {
        // Was about 440 bytes: the words array, a string per word, a list and the result.
        ulong[] ids = [];
        var bytes = AllocationMeter.PerHotCall(() => ids = ToolArguments.Ids("111111111111111111, 222222222222222222, 333333333333333333", "ids"));

        Assert.Equal(3, ids.Length);
        Assert.InRange(bytes, 1, 64);
    }
}
