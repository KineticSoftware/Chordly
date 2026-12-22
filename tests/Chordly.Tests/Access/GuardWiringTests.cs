using Chordly.Hosting;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Tests.Access;

/// <summary>The services the real server is built from put the guard in front of Discord (R-115).</summary>
public class GuardWiringTests
{
    [Fact]
    public async Task The_client_the_server_builds_refuses_another_server()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Discord:Token"] = FakeDiscordHandler.Token,
            ["Discord:AllowedGuildIds"] = "100",

            // A name that cannot resolve, so that without the guard this never reaches Discord.
            ["Discord:Hostname"] = "discord.invalid",
        });
        builder.Services.AddChordlyCore();
        using var host = builder.Build();
        var rest = host.Services.GetRequiredService<RestClient>();

        await Assert.ThrowsAsync<McpException>(() => rest.GetGuildAsync(200, cancellationToken: TestContext.Current.CancellationToken));
    }
}
