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
}
