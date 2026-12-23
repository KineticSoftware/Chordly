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
