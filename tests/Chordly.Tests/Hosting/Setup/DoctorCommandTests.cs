using System.Net;
using Chordly.Hosting.Setup;
using Chordly.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Chordly.Tests.Hosting.Setup;

/// <summary>The command around the checks: it reads the settings the way the server does.</summary>
public class DoctorCommandTests
{
    private static async Task<(int Exit, string Report)> RunAsync(string[] args, FakeDiscordHandler? discord = null, params (string Name, string Value)[] settings)
    {
        var values = settings.ToDictionary(s => s.Name, s => s.Value, StringComparer.Ordinal);
        using StringWriter output = new();

        var exit = await DoctorCommand.RunAsync(
            args,
            name => values.GetValueOrDefault(name),
            output,
            TestContext.Current.CancellationToken,
            discord is null ? null : services => services.Replace(ServiceDescriptor.Singleton(discord.CreateClient())));

        return (exit, output.ToString());
    }

    [Theory]
    [InlineData(new[] { "--doctor" }, true)]
    [InlineData(new[] { "--doctor=true" }, true)]
    [InlineData(new[] { "--client-config", "codex" }, false)]
    public void The_flag_is_recognised(string[] args, bool requested) => Assert.Equal(requested, DoctorCommand.IsRequested(args));

    [Fact]
    public async Task The_settings_in_force_are_the_ones_checked()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", """{"code":0,"message":"401: Unauthorized"}""", HttpStatusCode.Unauthorized);

        var (exit, report) = await RunAsync(["--doctor"], discord, ("CHORDLY_DISCORD_TOKEN", FakeDiscordHandler.Token));

        Assert.Equal(1, exit);
        Assert.Contains("Discord rejected it", report, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Theory]
    [InlineData("CHORDLY_DISCORD_GUILD_ID", "my server", "Settings: CHORDLY_DISCORD_GUILD_ID must be")]
    [InlineData("CHORDLY_TOOL_GROUPS", "Nothing", "Settings: CHORDLY_TOOL_GROUPS has an unknown group")]
    [InlineData("CHORDLY_TRANSPORT", "carrier-pigeon", "Settings: Unknown transport")]
    [InlineData("CHORDLY_READONLY", "yes", "Settings: CHORDLY_READONLY (Discord:Tools:ReadOnly) must be true or false.")]
    [InlineData("CHORDLY_PRESENCE_HOLD_SECONDS", "soon", "Settings: CHORDLY_PRESENCE_HOLD_SECONDS (Discord:Presence:HoldSeconds) must be a whole number.")]
    [InlineData("CHORDLY_DISCORD_TOKEN_FILE", "no-such-token-file", "Settings: ")]
    public async Task A_bad_setting_is_reported_before_discord_is_asked(string name, string value, string message)
    {
        FakeDiscordHandler discord = new();

        var (exit, report) = await RunAsync(["--doctor"], discord, ("CHORDLY_DISCORD_TOKEN", FakeDiscordHandler.Token), (name, value));

        Assert.Equal(1, exit);
        Assert.Contains($"PROBLEM  {message}", report, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task An_http_setup_the_server_would_refuse_to_start_is_a_problem()
    {
        FakeDiscordHandler discord = new();

        var (exit, report) = await RunAsync(
            ["--doctor"], discord, ("CHORDLY_DISCORD_TOKEN", FakeDiscordHandler.Token), ("CHORDLY_TRANSPORT", "http"), ("CHORDLY_HTTP_URL", "http://0.0.0.0:8085"));

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Settings: Refusing to listen", report, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    // The Discord library reads settings of its own from the same section, which SettingKinds does not know. No fake client here,
    // because a fake one would not read them; the token is malformed, so nothing can be sent to Discord.
    [Fact]
    public async Task A_bad_setting_of_the_discord_library_is_reported_not_a_crash()
    {
        var (exit, report) = await RunAsync(["--doctor", "--Discord:Version=abc"], settings: ("CHORDLY_DISCORD_TOKEN", "not-a-real-token"));

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Settings: ", report, StringComparison.Ordinal);
        Assert.Contains("Discord:Version", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_option_written_after_the_flag_is_still_read()
    {
        FakeDiscordHandler discord = new();

        var (exit, report) = await RunAsync(
            ["--doctor", "--Discord:ToolCallTimeoutSeconds=99999"], discord, ("CHORDLY_DISCORD_TOKEN", FakeDiscordHandler.Token));

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Settings: Discord:ToolCallTimeoutSeconds", report, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_missing_token_is_a_problem()
    {
        var (exit, report) = await RunAsync(["--doctor"]);

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Settings: CHORDLY_DISCORD_TOKEN is not set.", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_token_that_is_not_a_bot_token_is_a_problem()
    {
        var (exit, report) = await RunAsync(["--doctor"], settings: ("CHORDLY_DISCORD_TOKEN", "not a token"));

        Assert.Equal(1, exit);
        Assert.Contains("PROBLEM  Token: CHORDLY_DISCORD_TOKEN is not a valid bot token", report, StringComparison.Ordinal);
    }
}
