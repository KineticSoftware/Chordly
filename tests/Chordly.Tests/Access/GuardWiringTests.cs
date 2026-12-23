using Chordly.Hosting;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Tests.Access;

/// <summary>The services the real server is built from put the guard and preview mode in front of Discord (R-115, R-117).</summary>
public class GuardWiringTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("200")]
    public async Task The_client_the_server_builds_previews_a_change(string? allowed)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Discord:Token"] = FakeDiscordHandler.Token,
            ["Discord:AllowedGuildIds"] = allowed,
            ["Discord:Preview"] = "true",

            // A name that cannot resolve, so that without preview mode this never reaches Discord.
            ["Discord:Hostname"] = "discord.invalid",
        });
        builder.Services.AddChordlyCore();
        using var host = builder.Build();
        var rest = host.Services.GetRequiredService<RestClient>();

        var refused = await Assert.ThrowsAsync<McpException>(() => rest.LeaveGuildAsync(200, cancellationToken: TestContext.Current.CancellationToken));

        Assert.StartsWith("Preview mode", refused.Message, StringComparison.Ordinal);
    }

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
