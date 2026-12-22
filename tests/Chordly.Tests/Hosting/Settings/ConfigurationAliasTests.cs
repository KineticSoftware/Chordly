using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Microsoft.Extensions.Configuration;

namespace Chordly.Tests.Hosting.Settings;

public class ConfigurationAliasTests
{
    private static IConfiguration Build(Dictionary<string, string?> env)
        => new ConfigurationBuilder().AddDiscordEnvironmentAliases(name => env.GetValueOrDefault(name)).Build();

    [Fact]
    public void Maps_the_plain_environment_variables()
    {
        var config = Build(new() { ["CHORDLY_DISCORD_TOKEN"] = "tok", ["CHORDLY_DISCORD_GUILD_ID"] = "42" });
        Assert.Equal("tok", config["Discord:Token"]);
        Assert.Equal("42", config["Discord:DefaultGuildId"]);
    }

    [Fact]
    public void The_presence_hold_is_mapped()
        => Assert.Equal("45", Build(new() { ["CHORDLY_PRESENCE_HOLD_SECONDS"] = "45" })["Discord:Presence:HoldSeconds"]);

    [Fact]
    public void The_tools_page_switch_is_mapped_and_on_by_default()
    {
        Assert.Equal("false", Build(new() { ["CHORDLY_HTTP_TOOLS_PAGE"] = "false" })["Discord:Http:ToolsPage"]);
        Assert.Null(Build(new())["Discord:Http:ToolsPage"]);
        Assert.True(new HttpAccessOptions().ToolsPage);
    }

    [Theory]
    [InlineData("\"abc.def\"", "abc.def")]
    [InlineData("'abc.def'", "abc.def")]
    [InlineData("  abc.def  ", "abc.def")]
    [InlineData("\"abc.def", "\"abc.def")]
    public void Strips_matching_quotes_and_whitespace(string raw, string expected)
        => Assert.Equal(expected, Build(new() { ["CHORDLY_DISCORD_TOKEN"] = raw })["Discord:Token"]);

    [Fact]
    public void Blank_values_are_ignored()
    {
        var config = Build(new() { ["CHORDLY_DISCORD_TOKEN"] = "   ", ["CHORDLY_DISCORD_GUILD_ID"] = "" });
        Assert.Null(config["Discord:Token"]);
        Assert.Null(config["Discord:DefaultGuildId"]);
    }
}
