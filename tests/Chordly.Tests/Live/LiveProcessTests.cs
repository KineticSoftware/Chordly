using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>Starting Chordly for the live run. Nothing here contacts Discord.</summary>
public class LiveProcessTests
{
    /// <summary>What a process is started with here: the token of no bot, and nothing that would connect to Discord by itself.</summary>
    internal static Dictionary<string, string?> Environment(string dataDirectory) => LiveRun.EnvironmentWith(
        LiveRun.EnvironmentFor("100000000000000007", dataDirectory, preview: false, tokenFile: null),
        [("CHORDLY_DISCORD_TOKEN", FakeDiscordHandler.Token), ("CHORDLY_DISCORD_TOKEN_FILE", null)]);

    [Fact]
    public async Task The_invite_link_of_a_run_names_the_application_as_the_run_looks_for_it()
    {
        var exit = await LiveProcess.RunChordlyAsync(["--print-invite"], Environment("data"));

        Assert.Null(LiveGuards.ExitProblem(exit, 0, [$"client_id={FakeDiscordHandler.BotId}&"]));
    }

    [Fact]
    public async Task A_command_that_fails_gives_its_exit_code_and_what_it_wrote()
    {
        var environment = LiveRun.EnvironmentWith(Environment("data"), [("CHORDLY_TRANSPORT", "carrier-pigeon")]);

        var exit = await LiveProcess.RunChordlyAsync([], environment);

        Assert.Equal(2, exit.Code);
        Assert.Contains("Unknown transport", exit.Error, StringComparison.Ordinal);
        Assert.Empty(exit.Output);
    }

    [Fact]
    public async Task A_server_runs_until_it_is_disposed()
    {
        var server = LiveProcess.StartChordly(["--no-startup-check"], LiveRun.EnvironmentWith(Environment("data"), LiveHttp.Settings(LiveHttp.NewToken())));
        var address = LiveHttp.AddressIn(await server.Log.WaitAsync(LiveHttp.Listening, TimeSpan.FromMinutes(1)));
        Assert.NotNull(address);
        Assert.True(server.IsRunning);

        await server.DisposeAsync();

        Assert.False(await LiveHttp.HealthyAsync(address, TimeSpan.Zero));
    }
}
