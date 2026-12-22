using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Hosting.Settings;

/// <summary>The bot identity settings and their validation.</summary>
public class ChordlyOptionsTests
{
    [Fact]
    public void Identity_environment_variables_map_onto_configuration()
    {
        var env = new Dictionary<string, string>
        {
            ["CHORDLY_BOT_NICKNAME"] = "\"Aurora\"",
            ["CHORDLY_BOT_BIO"] = "Helper",
            ["CHORDLY_BOT_AVATAR_PATH"] = "/img/a.png",
            ["CHORDLY_BOT_BANNER_PATH"] = "/img/b.png",
            ["CHORDLY_BOT_APPLY_IDENTITY"] = "true",
        };

        var config = new ConfigurationBuilder().AddDiscordEnvironmentAliases(name => env.GetValueOrDefault(name)).Build();
        var options = config.GetSection(ChordlyOptions.SectionName).Get<ChordlyOptions>()!;

        Assert.Equal("Aurora", options.Identity.Nickname);
        Assert.Equal("Helper", options.Identity.Bio);
        Assert.Equal("/img/a.png", options.Identity.AvatarPath);
        Assert.Equal("/img/b.png", options.Identity.BannerPath);
        Assert.True(options.Identity.ApplyOnStartup);
    }

    [Fact]
    public void Identity_is_off_by_default()
    {
        Assert.False(new ChordlyOptions().Identity.ApplyOnStartup);
    }

    [Fact]
    public void Applying_the_identity_needs_a_default_server()
    {
        var result = new ChordlyOptionsValidator().Validate(null, new ChordlyOptions
        {
            Token = "x",
            Identity = new BotIdentityOptions { ApplyOnStartup = true, Nickname = "Aurora" },
        });

        Assert.True(result.Failed);
        Assert.Contains("CHORDLY_DISCORD_GUILD_ID", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(33, 0)]
    [InlineData(0, 191)]
    public void Identity_text_lengths_are_validated(int nicknameLength, int bioLength)
    {
        var result = new ChordlyOptionsValidator().Validate(null, new ChordlyOptions
        {
            Token = "x",
            DefaultGuildId = "123456789012345678",
            Identity = new BotIdentityOptions
            {
                Nickname = nicknameLength == 0 ? null : new string('n', nicknameLength),
                Bio = bioLength == 0 ? null : new string('b', bioLength),
            },
        });

        Assert.True(result.Failed);
    }

    [Fact]
    public void A_valid_identity_passes_validation()
    {
        var result = new ChordlyOptionsValidator().Validate(null, new ChordlyOptions
        {
            Token = "x",
            DefaultGuildId = "123456789012345678",
            Identity = new BotIdentityOptions { ApplyOnStartup = true, Nickname = "Aurora", Bio = "Helper" },
        });

        Assert.True(result.Succeeded);
    }
}
