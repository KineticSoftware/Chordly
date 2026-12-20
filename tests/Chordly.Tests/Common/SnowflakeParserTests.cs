using Chordly.Common;
using ModelContextProtocol;

namespace Chordly.Tests.Common;

public class SnowflakeParserTests
{
    [Theory]
    [InlineData("1", 1UL)]
    [InlineData("  123456789012345678 ", 123456789012345678UL)]
    [InlineData("18446744073709551615", ulong.MaxValue)]
    public void Parses_valid_ids(string input, ulong expected)
    {
        Assert.True(SnowflakeParser.TryParse(input, out var id));
        Assert.Equal(expected, id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("12ab")]
    [InlineData("1.5")]
    [InlineData("18446744073709551616")]
    [InlineData("123456789012345678901")]
    public void Rejects_invalid_ids(string? input)
        => Assert.False(SnowflakeParser.TryParse(input, out _));

    [Fact]
    public void Require_names_the_parameter_in_the_error()
    {
        var ex = Assert.Throws<McpException>(() => SnowflakeParser.Require("abc", "channelId"));
        Assert.Contains("channelId", ex.Message);
    }

    [Fact]
    public void Optional_treats_blank_as_missing()
    {
        Assert.Null(SnowflakeParser.Optional(null, "before"));
        Assert.Null(SnowflakeParser.Optional("  ", "before"));
        Assert.Equal(7UL, SnowflakeParser.Optional("7", "before"));
    }
}
