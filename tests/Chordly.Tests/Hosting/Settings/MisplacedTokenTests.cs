using Chordly.Hosting.Settings;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Hosting.Settings;

/// <summary>A bot token put into a setting that is not a token.</summary>
public class MisplacedTokenTests
{
    // Put together here, so that no file holds text shaped like a real token.
    internal static readonly string Token = Shaped(26, 6, 38);

    private static string Shaped(int id, int time, int signature)
        => string.Join('.', new string('M', id), new string('G', time), new string('s', signature));

    private static IConfiguration Configuration(string key, string value)
        => new ConfigurationBuilder().AddInMemoryCollection([new(key, value)]).Build();

    [Theory]
    [InlineData("CHORDLY_PERSONA_FILE")]
    [InlineData("CHORDLY_BOT_NICKNAME")]
    [InlineData("CHORDLY_BOT_BIO")]
    [InlineData("CHORDLY_PRESENCE_ACTIVITY")]
    [InlineData("CHORDLY_DATA_DIR")]
    [InlineData("CHORDLY_DISCORD_TOKEN_FILE")]
    [InlineData("CHORDLY_HTTP_URL")]
    public void A_token_in_another_setting_is_found_and_not_repeated(string variable)
    {
        var problem = MisplacedToken.Problem(CommandLineSettings.Parse([]), name => name == variable ? Token : null);

        Assert.StartsWith(variable + " holds what looks like a bot token", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CHORDLY_DISCORD_TOKEN")]
    [InlineData("CHORDLY_HTTP_TOKEN")]
    public void A_token_where_a_token_goes_is_fine(string variable)
        => Assert.Null(MisplacedToken.Problem(CommandLineSettings.Parse([]), name => name == variable ? Token : null));

    [Theory]
    [InlineData("--url")]
    [InlineData("--groups")]
    [InlineData("--application-id")]
    public void A_token_in_a_command_option_is_found(string option)
    {
        var problem = MisplacedToken.Problem(CommandLineSettings.Parse([option, "http://" + Token]), static _ => null);

        Assert.StartsWith(option + " holds what looks like a bot token", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Discord:Identity:Bio")]
    [InlineData("Discord:Persona:File")]
    [InlineData("Logging:LogLevel:Default")]
    [InlineData("Kestrel:Endpoints:a:Url")]
    [InlineData("environment")]
    [InlineData("applicationName")]
    [InlineData("contentRoot")]
    [InlineData("urls")]
    [InlineData("http_ports")]
    [InlineData("https_ports")]
    [InlineData("hostingStartupAssemblies")]
    [InlineData("hostingStartupExcludeAssemblies")]
    [InlineData("hostBuilder:reloadConfigOnChange")]
    public void A_token_in_the_configuration_is_found_wherever_it_came_from(string key)
    {
        var problem = MisplacedToken.Problem(Configuration(key, "x/" + Token));

        Assert.StartsWith(key + " holds what looks like a bot token", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Discord:Token")]
    [InlineData("discord:http:token")]
    [InlineData("Discord:BotToken")]
    [InlineData("Another:Section")]
    public void A_token_under_a_token_key_or_another_programs_section_is_fine(string key)
        => Assert.Null(MisplacedToken.Problem(Configuration(key, Token)));

    [Theory]
    [InlineData("contentRoot")]
    [InlineData("a_setting_nobody_listed")]
    public void Every_setting_that_only_the_host_reads_is_looked_at(string key)
    {
        var problem = MisplacedToken.HostProblem(Configuration(key, Token));

        Assert.StartsWith($"The host setting {key} holds what looks like a bot token", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Discord:Token")]
    [InlineData("SomeBot_TOKEN")]
    public void A_host_setting_for_a_token_is_fine(string key)
        => Assert.Null(MisplacedToken.HostProblem(Configuration(key, Token)));

    [Fact]
    public void A_host_setting_named_with_a_token_is_not_repeated()
    {
        var problem = MisplacedToken.HostProblem(Configuration(Token, "x"));

        Assert.StartsWith("The name of a host setting holds", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_key_that_holds_a_token_is_not_repeated()
    {
        var problem = MisplacedToken.Problem(Configuration("Logging:LogLevel:" + Token, "Debug"));

        Assert.StartsWith("A key under Logging holds", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(23, 6, 27)]
    [InlineData(24, 6, 27)]
    [InlineData(26, 6, 38)]
    [InlineData(28, 7, 38)]
    public void Every_length_of_bot_token_is_recognised(int id, int time, int signature)
        => Assert.True(MisplacedToken.HoldsBotToken(Shaped(id, time, signature)));

    [Theory]
    [InlineData("personas/my.team.voice.md")]
    [InlineData("C:\\Users\\someone\\very-long-folder-name-of-thirty\\a.b.c")]
    [InlineData("http://127.0.0.1:8085")]
    [InlineData("com.example.an-application-with-a-long-name.module.part")]
    public void Ordinary_values_are_not_taken_for_a_token(string value)
        => Assert.False(MisplacedToken.HoldsBotToken(value));
}
