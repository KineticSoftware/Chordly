using Chordly.Common;
using ModelContextProtocol;

namespace Chordly.Tests.Common;

public class ToolArgumentsChoiceTests
{
    [Theory]
    [InlineData("last_message_time", 3)]
    [InlineData("LastMessageTime", 3)]
    [InlineData("last message time", 3)]
    [InlineData("last-message-time", 3)]
    [InlineData("  Relevance", 1)]
    [InlineData("ARCHIVE_TIME", 4)]
    public void A_word_matches_whatever_the_case_spaces_hyphens_and_underscores(string given, int expected)
        => Assert.Equal(expected, ToolArguments.Choice(given, "sortBy", ("relevance", 1), ("creation_time", 2), ("last_message_time", 3), ("archive_time", 4)));

    [Theory]
    [InlineData("")]
    [InlineData("relevanc")]
    [InlineData("relevances")]
    [InlineData("last_message")]
    public void A_word_that_only_partly_matches_is_refused_and_the_choices_are_listed(string given)
    {
        var error = Assert.Throws<McpException>(() => ToolArguments.Choice(given, "sortBy", ("relevance", 1), ("creation_time", 2)));
        Assert.Equal("sortBy must be one of: relevance, creation_time.", error.Message);
    }

    [Fact]
    public void An_array_of_choices_works_the_same_as_inline_ones()
    {
        (string, int)[] choices = [("a_b", 1), ("c", 2)];
        Assert.Equal(1, ToolArguments.Choice("AB", "x", choices));
    }
}
