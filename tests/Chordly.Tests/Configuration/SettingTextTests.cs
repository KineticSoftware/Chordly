using Chordly.Configuration;

namespace Chordly.Tests.Configuration;

/// <summary>When an error message may repeat what was typed.</summary>
public class SettingTextTests
{
    [Theory]
    [InlineData("")]
    [InlineData("carrier-pigeon")]
    [InlineData("123456789012345")]
    public void A_value_too_short_to_be_a_token_is_quoted(string value)
        => Assert.Equal($"'{value}'", SettingText.Quoted(value));

    [Theory]
    [InlineData("1234567890123456")]
    [InlineData("a-token-of-some-length.with.parts")]
    public void A_value_that_could_be_a_token_is_not_repeated(string value)
        => Assert.Equal("(not shown, in case it is a token)", SettingText.Quoted(value));

    [Theory]
    [InlineData("short-name", true)]
    [InlineData("personas/a-long-persona-name.md", true)]
    [InlineData("a-long-token-like-text-here", false)]
    [InlineData("folder/a-long-token-like-text-here", false)]
    public void A_path_is_shown_only_when_it_cannot_be_a_token(string path, bool shown)
        => Assert.Equal(shown, SettingText.CanShowPath(path));
}
