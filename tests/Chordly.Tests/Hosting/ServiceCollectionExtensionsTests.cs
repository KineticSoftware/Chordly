using Chordly.Common;
using Chordly.Hosting;
using Chordly.Hosting.Stdio;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NetCord.Hosting.Rest;

namespace Chordly.Tests.Hosting;

public class ServiceCollectionExtensionsTests
{
    [Fact]
    public void The_registered_server_has_the_configured_instructions_and_the_tools()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Discord:Persona:Enabled"] = "false" })
            .Build();
        var services = new ServiceCollection();

        services.AddChordlyMcpServer(configuration);

        using var provider = services.BuildServiceProvider();
        Assert.Equal(ServiceCollectionExtensions.InstructionsFor(configuration), provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ServerInstructions);
        Assert.Contains(provider.GetServices<McpServerTool>(), tool => tool.ProtocolTool.Name == "send_message");
    }

    [Fact]
    public void The_persona_file_is_read_at_registration_and_not_for_every_request()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "Speak softly.");
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Discord:Persona:File"] = file })
                .Build();
            var services = new ServiceCollection();
            services.AddChordlyMcpServer(configuration);
            File.WriteAllText(file, "Shout.");

            // The stateless HTTP transport makes new options for every request, through this factory.
            using var provider = services.BuildServiceProvider();
            var factory = provider.GetRequiredService<IOptionsFactory<McpServerOptions>>();
            var first = factory.Create(Options.DefaultName).ServerInstructions;
            var second = factory.Create(Options.DefaultName).ServerInstructions;

            Assert.EndsWith(" Speak softly.", first, StringComparison.Ordinal);
            Assert.Same(first, second);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Requests_to_Discord_go_through_the_handler_that_pools_answers()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Discord:Token"] = FakeDiscordHandler.Token })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddChordlyCore();

        using var provider = services.BuildServiceProvider();

        Assert.IsType<PooledRequestHandler>(provider.GetRequiredService<IOptions<RestClientOptions>>().Value.RequestHandler);
    }

    [Fact]
    public async Task The_stdio_transport_is_Chordlys_own_and_the_streams_are_opened_when_it_is_made()
    {
        var opened = 0;
        var services = new ServiceCollection();
        services.AddMcpServer().WithChordlyStdio(
            () => { opened++; return new MemoryStream(); },
            () => { opened++; return new MemoryStream(); });
        await using var provider = services.BuildServiceProvider();

        Assert.Equal(0, opened);
        var transport = Assert.Single(provider.GetServices<ITransport>());

        Assert.IsType<PooledStdioTransport>(transport);
        Assert.Equal(2, opened);
    }

    [Fact]
    public void The_processs_input_can_be_stopped_and_its_output_is_buffered()
    {
        using var input = ServiceCollectionExtensions.StandardInput();
        using var output = ServiceCollectionExtensions.StandardOutput();

        Assert.IsType<CancellableStdinStream>(input);
        Assert.IsType<BufferedStream>(output);
    }
}
