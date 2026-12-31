namespace Chordly.Tests.Live;

/// <summary>How the variables are read.</summary>
public class LiveRestoreValuesTests
{
    private static readonly string s_picture = LiveFiles.Png(1);

    /// <summary>The words stand for what Discord takes, and <c>none</c> for nothing.</summary>
    [Fact]
    public void Words_and_names_are_read()
    {
        var values = Read(
            ("VERIFICATION_LEVEL", "very_high"), ("NOTIFICATIONS", "all_messages"), ("CONTENT_FILTER", "disabled"), ("AFK_TIMEOUT", "3600"),
            ("BOOST_BAR", "true"), ("SYSTEM_CHANNEL_FLAGS", "join_messages, setup_tips"), ("DESCRIPTION", "none"), ("LOCALE", "es-419"),
            ("SYSTEM_CHANNEL", "#general"), ("AFK_CHANNEL", "None"), ("ICON", s_picture), ("DISCOVERY_SPLASH", "NONE"),
            ("WELCOME_CHANNELS", "general | Say hello | 👋\n #rules | Read this \n"), ("ONBOARDING_CHANNELS", "general, #rules"), ("ONBOARDING_MODE", "advanced"),
            ("BOT_NICKNAME", "none"), ("NAME", "  "));

        Assert.Equal(4, values.Numbers["verification_level"]);
        Assert.Equal(0, values.Numbers["default_message_notifications"]);
        Assert.Equal(0, values.Numbers["explicit_content_filter"]);
        Assert.Equal(3600, values.Numbers["afk_timeout"]);
        Assert.Equal(5, values.Numbers["system_channel_flags"]);
        Assert.True(values.BoostBar!.Value);
        Assert.Null(values.Texts["description"]);
        Assert.Equal("es-419", values.Texts["preferred_locale"]);
        Assert.Equal("general", values.Channels["system_channel_id"]);
        Assert.Null(values.Channels["afk_channel_id"]);
        Assert.Equal(Convert.FromBase64String(s_picture.Split(',')[1]), values.Icon!.Value);
        Assert.Null(values.Texts["discovery_splash"]);
        Assert.Equal([new WantedWelcomeChannel("general", "Say hello", "👋"), new WantedWelcomeChannel("rules", "Read this", null)], values.WelcomeChannels!.Value);
        Assert.Equal(["general", "rules"], values.OnboardingChannels!.Value);
        Assert.Equal(1, values.OnboardingMode!.Value);
        Assert.Null(values.BotNickname!.Value);

        // A blank value is no value: the name is left alone.
        Assert.False(values.Texts.ContainsKey("name"));
        Assert.Contains("NAME", values.Unset);
    }

    /// <summary>With nothing set there is nothing wanted, and every variable is said to be unset.</summary>
    [Fact]
    public void Nothing_set_wants_nothing()
    {
        var values = Read();

        Assert.Empty(values.Texts);
        Assert.Empty(values.Numbers);
        Assert.Empty(values.Channels);
        Assert.Null(values.Icon);
        Assert.Null(values.BoostBar);
        Assert.Null(values.Widget);
        Assert.Null(values.WelcomeChannels);
        Assert.Equal(values.Variables, values.Unset);
    }

    /// <summary>A value that will not do is refused by the variable's name, without the value.</summary>
    /// <param name="variable">The variable.</param>
    /// <param name="value">What it holds.</param>
    [Theory]
    [InlineData("NAME", "none")]
    [InlineData("NAME", "x")]
    [InlineData("LOCALE", "English!")]
    [InlineData("VERIFICATION_LEVEL", "highest")]
    [InlineData("NOTIFICATIONS", "pings")]
    [InlineData("CONTENT_FILTER", "everyone")]
    [InlineData("AFK_TIMEOUT", "61")]
    [InlineData("BOOST_BAR", "yes")]
    [InlineData("SYSTEM_CHANNEL_FLAGS", "join_messages,all_of_them")]
    [InlineData("WIDGET", "on")]
    [InlineData("WELCOME_SCREEN", "off")]
    [InlineData("ONBOARDING", "enabled")]
    [InlineData("ONBOARDING_MODE", "simple")]
    [InlineData("WELCOME_CHANNELS", "secretchannel")]
    [InlineData("SYSTEM_CHANNEL_FLAGS", ",")]
    [InlineData("ONBOARDING_CHANNELS", " , ")]
    [InlineData("DISCOVERY_SPLASH", "bm90IGEgcGljdHVyZQ==")]
    [InlineData("NAME", "None")]
    [InlineData("BOT_NICKNAME", "a nickname far too long for Discord to take")]
    [InlineData("ICON", "bm90IGEgcGljdHVyZQ==")]
    [InlineData("ICON", "data:image/png")]
    public void A_wrong_value_names_the_variable_and_not_the_value(string variable, string value)
    {
        var refused = Assert.Throws<LiveRestoreException>(() => Read((variable, value)));

        Assert.Contains(LiveRestoreValues.Prefix + variable, refused.Message, StringComparison.Ordinal);
        if (value is not ("none" or "None" or "x" or "," or " , " or "on" or "off" or "yes" or "61"))
        {
            Assert.DoesNotContain(value, refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary><c>none</c> empties a list, however it is written.</summary>
    [Fact]
    public void None_empties_a_list()
    {
        var values = Read(("SYSTEM_CHANNEL_FLAGS", "None"), ("ONBOARDING_CHANNELS", "NONE"), ("WELCOME_CHANNELS", "nOnE"), ("VERIFICATION_LEVEL", "None"), ("ICON", "None"));

        Assert.Equal(0, values.Numbers["system_channel_flags"]);
        Assert.Empty(values.OnboardingChannels!.Value);
        Assert.Empty(values.WelcomeChannels!.Value);
        Assert.Equal(0, values.Numbers["verification_level"]);
        Assert.Null(values.Icon!.Value);
    }

    /// <summary>A picture is one that starts and ends as its type does, so one that was cut off is refused.</summary>
    /// <param name="type">The type it is.</param>
    /// <param name="file">The whole of a small file of that type, in hexadecimal.</param>
    [Theory]
    [InlineData("image/png", "89504E470D0A1A0A0000000049454E44AE426082")]
    [InlineData("image/jpeg", "FFD8FFE000000000FFD9")]
    [InlineData("image/gif", "47494638396100003B")]
    public void A_picture_that_is_cut_off_is_not_taken(string type, string file)
    {
        var whole = Convert.FromHexString(file);

        Assert.Equal(type, LiveRestoreValues.ImageType(whole));
        Assert.Null(LiveRestoreValues.ImageType(whole.AsSpan(..^1)));
        var refused = Assert.Throws<LiveRestoreException>(() => Read(("ICON", Convert.ToBase64String(whole[..^1]))));
        Assert.Contains("CHORDLY_LIVE_SERVER_ICON ", refused.Message, StringComparison.Ordinal);
        Assert.Equal(whole, Read(("ICON", Convert.ToBase64String(whole))).Icon!.Value);
    }

    /// <summary>Every wrong variable is named at once.</summary>
    [Fact]
    public void All_wrong_variables_are_named_together()
    {
        var refused = Assert.Throws<LiveRestoreException>(() => Read(("WIDGET", "maybe"), ("ONBOARDING", "maybe"), ("WELCOME_CHANNELS", "a\nb")));

        Assert.Contains("CHORDLY_LIVE_SERVER_WIDGET ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("CHORDLY_LIVE_SERVER_ONBOARDING ", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1, refused.Message.Split("CHORDLY_LIVE_SERVER_WELCOME_CHANNELS").Length - 1);
    }

    /// <summary>Each channel setting is known by its variable.</summary>
    [Fact]
    public void A_channel_setting_has_its_variable()
        => Assert.Equal("CHORDLY_LIVE_SERVER_UPDATES_CHANNEL", LiveRestoreValues.ChannelVariable("public_updates_channel_id"));

    private static LiveRestoreValues Read(params (string Name, string? Value)[] variables) => LiveRestoreValues.Read(LiveRestoreFake.Environment(variables));
}
