using Chordly.Configuration;
using Chordly.Hosting.Settings;

namespace Chordly.Tests.Hosting.Settings;

public class OptionsValidatorTests
{
    private readonly ChordlyOptionsValidator _validator = new();

    [Fact]
    public void Missing_token_fails_with_fix_it_message()
    {
        var result = _validator.Validate(null, new ChordlyOptions());
        Assert.True(result.Failed);
        Assert.Contains("CHORDLY_DISCORD_TOKEN", result.FailureMessage);
    }

    [Fact]
    public void Bad_default_guild_fails()
        => Assert.True(_validator.Validate(null, new ChordlyOptions { Token = "t", DefaultGuildId = "abc" }).Failed);

    [Fact]
    public void Token_alone_is_valid()
        => Assert.True(_validator.Validate(null, new ChordlyOptions { Token = "t" }).Succeeded);
}
