using System.Net;

namespace Chordly.Tests.Live;

/// <summary>How the live run talks to a server over HTTP, against a real server that does not contact Discord.</summary>
public class LiveHttpTests
{
    [Fact]
    public async Task Only_the_servers_own_token_opens_it()
    {
        var token = LiveHttp.NewToken();
        await using var server = LiveProcess.StartChordly(["--no-startup-check"], LiveRun.EnvironmentWith(LiveProcessTests.Environment("data"), LiveHttp.Settings(token)));
        var address = LiveHttp.AddressIn(await server.Log.WaitAsync(LiveHttp.Listening, TimeSpan.FromMinutes(1)));
        Assert.NotNull(address);

        Assert.True(await LiveHttp.HealthyAsync(address, TimeSpan.FromSeconds(30)));
        Assert.Equal(HttpStatusCode.Unauthorized, await LiveHttp.StatusAsync(address, token: null));
        Assert.Equal(HttpStatusCode.Unauthorized, await LiveHttp.StatusAsync(address, LiveHttp.NewToken()));
        await using var client = await LiveHttp.ConnectAsync(address, token);
        Assert.NotEmpty(await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(server.Log.Find(token));
    }

    [Theory]
    [InlineData("12:00:00 INFO  [Lifetime] Now listening on: http://127.0.0.1:40123", "http://127.0.0.1:40123/")]
    [InlineData("12:00:00 INFO  [Lifetime] Now listening on: http://0.0.0.0:40123", null)]
    [InlineData(null, null)]
    public void Only_an_address_on_this_machine_is_used(string? line, string? address)
        => Assert.Equal(address, LiveHttp.AddressIn(line)?.ToString());

    [Fact]
    public void Each_server_gets_a_token_of_its_own_that_is_long_enough()
    {
        Assert.NotEqual(LiveHttp.NewToken(), LiveHttp.NewToken());
        Assert.Equal(48, LiveHttp.NewToken().Length);
    }
}
