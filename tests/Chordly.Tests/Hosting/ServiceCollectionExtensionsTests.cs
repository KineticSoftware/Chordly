using Chordly.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;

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
}
