using Chordly.Configuration;
using Chordly.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Support;

/// <summary>
/// Runs the real tool classes behind a real stateless HTTP transport on a free loopback port, as <c>--transport http</c> does.
/// What a server can ask of a client differs between this and the in-memory stream that <see cref="TestMcpServer"/> uses.
/// </summary>
internal sealed class TestHttpMcpServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly McpClient _client;

    private TestHttpMcpServer(WebApplication app, McpClient client)
    {
        _app = app;
        _client = client;
    }

    public static async Task<TestHttpMcpServer> StartAsync(FakeDiscordHandler discord, Action<ChordlyOptions>? configure = null, McpClientOptions? clientOptions = null, ILoggerProvider? logs = null)
    {
        ChordlyOptions options = new() { Token = FakeDiscordHandler.Token, DefaultGuildId = McpTestHelpers.GuildId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        configure?.Invoke(options);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        if (logs is not null)
        {
            builder.Logging.AddProvider(logs);
        }

        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IOptions<ChordlyOptions>>(Options.Create(options));
        builder.Services.AddSingleton(discord.CreateClient());
        builder.Services.AddDiscordToolServices();
        builder.Services.AddMcpServer().WithHttpTransport(transport => transport.Stateless = true).WithDiscordTools();

        var app = builder.Build();
        app.MapMcp();
        await app.StartAsync();

        var transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = new Uri(app.Urls.First()), TransportMode = HttpTransportMode.StreamableHttp });
        return new TestHttpMcpServer(app, await McpClient.CreateAsync(transport, clientOptions));
    }

    public async Task<(bool IsError, string Text)> CallAsync(string tool, params (string Name, object? Value)[] arguments)
    {
        var result = await _client.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value), cancellationToken: TestContext.Current.CancellationToken);
        return (result.IsError == true, string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
    }

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync();
        await _app.DisposeAsync();
    }
}
