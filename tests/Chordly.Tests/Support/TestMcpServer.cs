using System.IO.Pipelines;
using Chordly.Configuration;
using Chordly.Hosting.Logging;
using Chordly.Hosting;
using Chordly.Presence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Support;

/// <summary>Runs the real tool classes in-process against a fake Discord HTTP layer, with an in-memory MCP client.</summary>
internal sealed class TestMcpServer : IAsyncDisposable
{
    private readonly IHost _host;

    public McpClient Client { get; }

    public IServiceProvider Services => _host.Services;

    public FakeDiscordHandler Discord { get; }

    /// <summary>A folder of its own for this server's state files; removed on dispose.</summary>
    public string DataDirectory { get; }

    private TestMcpServer(IHost host, McpClient client, FakeDiscordHandler discord, string dataDirectory)
    {
        DataDirectory = dataDirectory;
        _host = host;
        Client = client;
        Discord = discord;
    }

    public static async Task<TestMcpServer> StartAsync(FakeDiscordHandler discord, string? defaultGuildId = null, int toolCallTimeoutSeconds = 120, Action<ChordlyOptions>? configure = null, ILoggerProvider? logs = null, McpClientOptions? clientOptions = null, LogLevel? toolLogLevel = null)
    {
        Pipe clientToServer = new(), serverToClient = new();

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        if (logs is not null)
        {
            builder.Logging.AddProvider(logs);
        }

        if (toolLogLevel is { } level)
        {
            builder.Logging.AddFilter(ToolCallLog.Category, level);
        }

        ChordlyOptions discordOptions = new() { Token = FakeDiscordHandler.Token, DefaultGuildId = defaultGuildId, ToolCallTimeoutSeconds = toolCallTimeoutSeconds };
        var dataDirectory = Path.Combine(Path.GetTempPath(), "chordly-tests-" + Guid.NewGuid().ToString("N"));
        discordOptions.DataDirectory = dataDirectory;
        configure?.Invoke(discordOptions);
        builder.Services.AddSingleton<IOptions<ChordlyOptions>>(Options.Create(discordOptions));
        builder.Services.AddSingleton(discord.CreateClient(Policies.From(discordOptions), discordOptions.Preview));
        builder.Services.AddDiscordToolServices();
        builder.Services
            .AddMcpServer(options => options.ServerInstructions = ServerPersona.Instructions(discordOptions.Persona))
            .WithChordlyStdio(() => clientToServer.Reader.AsStream(), () => serverToClient.Writer.AsStream())
            .WithDiscordTools();

        var host = builder.Build();
        await host.StartAsync();

        var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            clientOptions);

        return new TestMcpServer(host, client, discord, dataDirectory);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}
