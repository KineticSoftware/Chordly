using System.Net;
using Chordly.Hosting;
using Chordly.Tests.Support;

namespace Chordly.Tests.Hosting;

/// <summary>The start-up token check.</summary>
public class StartupCheckTests
{
    private static async Task<(bool Ok, string Error)> CheckAsync(Action<FakeDiscordHandler> routes)
    {
        FakeDiscordHandler discord = new();
        routes(discord);
        using StringWriter error = new();
        var ok = await new StartupCheck(discord.CreateClient(), error).RunAsync(CancellationToken.None);
        return (ok, error.ToString());
    }

    [Fact]
    public async Task The_start_up_check_names_the_bot_when_the_token_works()
    {
        var (ok, text) = await CheckAsync(d => d.On(HttpMethod.Get, "/users/@me", """{"id":"111111111111111111","username":"TestBot","discriminator":"0","avatar":null,"bot":true}"""));

        Assert.True(ok);
        Assert.Contains("connected to Discord as bot 'TestBot'", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_start_up_check_explains_a_rejected_token()
    {
        var (ok, text) = await CheckAsync(d => d.On(HttpMethod.Get, "/users/@me", FakeDiscordHandler.Error(0, "401: Unauthorized"), HttpStatusCode.Unauthorized));

        Assert.False(ok);
        Assert.Contains("rejected CHORDLY_DISCORD_TOKEN", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_start_up_check_explains_a_discord_outage_and_a_network_failure()
    {
        var (ok, text) = await CheckAsync(d => d.On(HttpMethod.Get, "/users/@me", FakeDiscordHandler.Error(0, "oops"), HttpStatusCode.BadRequest));
        Assert.False(ok);
        Assert.Contains("Could not reach Discord", text, StringComparison.Ordinal);

        FakeDiscordHandler broken = new() { Override = _ => throw new HttpRequestException("no route to host") };
        using StringWriter error = new();
        Assert.False(await new StartupCheck(broken.CreateClient(), error).RunAsync(CancellationToken.None));
        Assert.Contains("no route to host", error.ToString(), StringComparison.Ordinal);
    }
}
