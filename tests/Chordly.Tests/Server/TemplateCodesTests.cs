using Chordly.Server;
using ModelContextProtocol;

namespace Chordly.Tests.Server;

/// <summary>Which template codes are let into a request's address.</summary>
public class TemplateCodesTests
{
    [Theory]
    [InlineData("abc123", "abc123")]
    [InlineData(" hgM48av5Q69A ", "hgM48av5Q69A")]
    [InlineData("a-b_c", "a-b_c")]
    public void A_bare_code_is_taken_without_its_spaces(string input, string code)
        => Assert.Equal(code, TemplateCodes.Parse(input));

    [Theory]
    [InlineData("..")]
    [InlineData("../bans/1")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("%2e%2e")]
    [InlineData("abc?x=1")]
    [InlineData("abc#x")]
    [InlineData("https://discord.new/abc123")]
    [InlineData("a")]
    public void Anything_else_is_refused(string input)
    {
        var refused = Assert.Throws<McpException>(() => TemplateCodes.Parse(input));

        Assert.Contains("is not a template code", refused.Message, StringComparison.Ordinal);
    }
}
