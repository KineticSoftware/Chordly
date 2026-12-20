using Chordly.Common;
using ModelContextProtocol;

namespace Chordly.Tests.Common;

/// <summary>Reading comma-separated lists of words and IDs without building strings for each word.</summary>
public class ToolArgumentsListTests
{
    private static string[] Walk(string? csv)
    {
        List<string> words = [];
        foreach (var word in ToolArguments.EnumerateWords(csv))
        {
            words.Add(word.ToString());
        }

        return [.. words];
    }

    [Fact]
    public void Words_are_trimmed_and_empty_ones_are_skipped()
    {
        Assert.Equal(["a", "b", "c"], Walk(" a, b ,,c, "));
        Assert.Equal(["only"], Walk("only"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(" , ,, ")]
    public void A_list_without_words_has_none(string? csv)
        => Assert.Empty(Walk(csv));

    [Fact]
    public void The_walk_gives_the_same_words_as_splitting()
    {
        const string Text = " servers,application , ,x,y ,";

        Assert.Equal(ToolArguments.Words(Text), Walk(Text));
    }

    [Fact]
    public void Ids_keep_their_order_and_drop_repeats()
    {
        Assert.Equal([5UL, 6UL, 7UL], ToolArguments.Ids("5, 5,6 ,,5,7,", "ids"));
        Assert.Equal([123456789012345678UL], ToolArguments.Ids("123456789012345678", "ids"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(",,")]
    public void No_ids_gives_an_empty_list(string? csv)
        => Assert.Empty(ToolArguments.Ids(csv, "ids"));

    [Fact]
    public void A_long_list_of_ids_is_read_in_full()
    {
        var wanted = Enumerable.Range(1, 80).Select(i => (ulong)(1000 + i)).ToArray();
        var csv = string.Join(", ", wanted.Concat(wanted.Take(10)));

        Assert.Equal(wanted, ToolArguments.Ids(csv, "ids"));
    }

    [Theory]
    [InlineData("1,abc", "ids must be a Discord ID (digits only), got 'abc'.")]
    [InlineData("1, 0 ,2", "ids must be a Discord ID (digits only), got '0'.")]
    [InlineData("1,-5", "ids must be a Discord ID (digits only), got '-5'.")]
    public void A_word_that_is_not_an_id_is_named_in_the_error(string csv, string message)
        => Assert.Equal(message, Assert.Throws<McpException>(() => ToolArguments.Ids(csv, "ids")).Message);

    [Fact]
    public void An_id_taken_from_part_of_a_text_is_parsed_and_refused_like_a_string()
    {
        Assert.True(SnowflakeParser.TryParse(" 42 ".AsSpan(), out var id));
        Assert.Equal(42UL, id);
        Assert.False(SnowflakeParser.TryParse("4x".AsSpan(), out _));
        Assert.Equal(99UL, SnowflakeParser.Require("99".AsSpan(), "x"));
        Assert.Equal("x must be a Discord ID (digits only), got '4x'.", SnowflakeParser.Failure("4x", "x").Message);
        Assert.Equal("x is required.", SnowflakeParser.Failure("  ", "x").Message);
        Assert.Equal("x is required.", Assert.Throws<McpException>(() => SnowflakeParser.Require((string?)null, "x")).Message);
    }

    [Fact]
    public void The_joined_length_matches_the_joined_text()
    {
        Assert.Equal(string.Join(',', new[] { "ab", "c", "def" }).Length, ToolArguments.JoinedLength(["ab", "c", "def"]));
        Assert.Equal(2, ToolArguments.JoinedLength(["ab"]));
        Assert.Equal(0, ToolArguments.JoinedLength([]));
    }

    [Fact]
    public void A_choice_can_be_matched_from_part_of_a_text()
        => Assert.Equal(2, ToolArguments.Choice("very-high".AsSpan(), "q", ("low", 1), ("VeryHigh", 2)));
}
