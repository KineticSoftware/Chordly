using Chordly.Hosting.Settings;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Hosting.Settings;

/// <summary>A bot token put into a setting that is not the token.</summary>
public class MisplacedTokenTests
{
    // Put together here, so that no file holds text shaped like a real token.
    internal static readonly string Token = string.Join('.', new string('M', 26), new string('G', 6), new string('s', 38));

    private static readonly IConfiguration Nothing = new ConfigurationBuilder().Build();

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
        var problem = MisplacedToken.Problem(name => name == variable ? Token : null, [], Nothing);

        Assert.StartsWith(variable + " holds what looks like a bot token", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CHORDLY_DISCORD_TOKEN")]
    [InlineData("CHORDLY_HTTP_TOKEN")]
    public void A_token_where_a_token_goes_is_fine(string variable)
        => Assert.Null(MisplacedToken.Problem(name => name == variable ? Token : null, [], Nothing));

    [Theory]
    [InlineData("--environment=")]
    [InlineData("--Discord:Persona:File=C:\\somewhere\\")]
    [InlineData("--Logging:LogLevel:Default=")]
    public void A_token_in_a_host_argument_is_found(string start)
    {
        var problem = MisplacedToken.Problem(static _ => null, [start + Token], Nothing);

        Assert.StartsWith("A --Section:Key or host option holds", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_token_in_the_hosts_own_token_settings_is_fine()
    {
        var environment = new ConfigurationBuilder().AddInMemoryCollection([new("Discord:Token", Token), new("Discord:Http:Token", Token)]).Build();

        Assert.Null(MisplacedToken.Problem(static _ => null, ["--discord:token=" + Token, "--Discord:Http:Token=" + Token], environment));
    }

    [Fact]
    public void A_token_in_another_environment_key_is_found()
    {
        var environment = new ConfigurationBuilder().AddInMemoryCollection([new("Discord:Persona:File", Token)]).Build();

        Assert.StartsWith("A Discord__ environment variable holds", MisplacedToken.Problem(static _ => null, [], environment), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("personas/my.team.voice.md")]
    [InlineData("C:\\Users\\someone\\very-long-folder-name-of-thirty\\a.b.c")]
    [InlineData("http://127.0.0.1:8085")]
    [InlineData("com.example.an-application-with-a-long-name.module.part")]
    public void Ordinary_values_are_not_taken_for_a_token(string value)
        => Assert.False(MisplacedToken.HoldsBotToken(value));
}
