using Chordly.Hosting;
using Chordly.Hosting.Settings;

namespace Chordly.Tests.Hosting;

public class LaunchOptionsTests
{
    private static string? NoEnv(string _) => null;

    [Fact]
    public void Defaults_to_stdio()
    {
        var options = LaunchOptions.Parse(CommandLineSettings.Parse([]), NoEnv);
        Assert.Equal(TransportKind.Stdio, options.Transport);
        Assert.Equal("http://127.0.0.1:8085", options.HttpUrl);
    }

    [Fact]
    public void Arguments_override_environment()
    {
        string? Env(string name) => name == "CHORDLY_TRANSPORT" ? "stdio" : null;
        var options = LaunchOptions.Parse(CommandLineSettings.Parse(["--transport", "http", "--url=http://127.0.0.1:9000"]), Env);
        Assert.Equal(TransportKind.Http, options.Transport);
        Assert.Equal("http://127.0.0.1:9000", options.HttpUrl);
    }

    [Fact]
    public void The_urls_option_comes_after_url_and_before_the_variable()
    {
        static string? Variable(string name) => name == "CHORDLY_HTTP_URL" ? "http://127.0.0.1:1" : null;
        static LaunchOptions Parse(params string[] args)
        {
            var line = CommandLineSettings.Parse(args);
            return LaunchOptions.Parse(line, line.Over(Variable));
        }

        Assert.Equal("http://127.0.0.1:1", Parse().HttpUrl);
        Assert.Equal("http://127.0.0.1:2", Parse("--urls", "http://127.0.0.1:2").HttpUrl);
        Assert.Equal("http://127.0.0.1:3", Parse("--urls=http://127.0.0.1:2", "--url=http://127.0.0.1:3").HttpUrl);
        Assert.Equal("http://127.0.0.1:4", Parse("--urls=http://127.0.0.1:2", "--http-url=http://127.0.0.1:4").HttpUrl);
    }

    [Fact]
    public void Environment_selects_http()
    {
        string? Env(string name) => name == "CHORDLY_TRANSPORT" ? "HTTP" : null;
        Assert.Equal(TransportKind.Http, LaunchOptions.Parse(CommandLineSettings.Parse([]), Env).Transport);
    }

    [Theory]
    [InlineData("--transport")]
    [InlineData("--url")]
    public void A_flag_without_a_value_is_an_error_not_silently_ignored(string flag)
        => Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(CommandLineSettings.Parse([flag]), NoEnv));

    [Fact]
    public void Unknown_transport_is_rejected()
        => Assert.Throws<ArgumentException>(() => LaunchOptions.Parse(CommandLineSettings.Parse(["--transport", "carrier-pigeon"]), NoEnv));

    [Fact]
    public void Startup_check_is_on_unless_explicitly_skipped()
    {
        Assert.False(LaunchOptions.Parse(CommandLineSettings.Parse([]), NoEnv).SkipStartupCheck);
        Assert.True(LaunchOptions.Parse(CommandLineSettings.Parse(["--no-startup-check"]), NoEnv).SkipStartupCheck);
    }

    [Fact]
    public void A_transport_can_be_given_as_name_equals_value()
        => Assert.Equal(TransportKind.Http, LaunchOptions.Parse(CommandLineSettings.Parse(["--transport=http"]), _ => null).Transport);
}
