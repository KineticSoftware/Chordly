using ModelContextProtocol.Client;

namespace Chordly.Tests.Live;

/// <summary>One more server process over stdio, with settings of its own, a data folder of its own, and what it wrote.</summary>
internal sealed class LiveServer : IAsyncDisposable
{
    private readonly DirectoryInfo _data;

    private LiveServer(McpClient client, LiveLog log, DirectoryInfo data)
    {
        Client = client;
        Log = log;
        _data = data;
    }

    public McpClient Client { get; }

    /// <summary>The lines the server wrote to standard error, which is where it says how it started.</summary>
    public LiveLog Log { get; }

    /// <summary>Starts a server and connects to it.</summary>
    /// <param name="name">What it is called in the client's own messages.</param>
    /// <param name="environment">Gives the variables it is started with, for its data folder.</param>
    /// <param name="options">What the client can do, or null for the usual.</param>
    /// <param name="prepare">Puts files into the data folder before the start, or null.</param>
    /// <param name="arguments">The server's command line.</param>
    /// <returns>The server; it ends, and its folder goes, when it is disposed.</returns>
    public static async Task<LiveServer> StartAsync(
        string name, Func<string, Dictionary<string, string?>> environment, McpClientOptions? options = null, Action<string>? prepare = null, params string[] arguments)
    {
        var data = Directory.CreateTempSubdirectory("chordly-live-");
        try
        {
            prepare?.Invoke(data.FullName);
            var log = new LiveLog();
            return new LiveServer(await LiveRun.ConnectAsync(name, environment(data.FullName), log.Add, options, arguments), log, data);
        }
        catch
        {
            data.Delete(recursive: true);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        _data.Delete(recursive: true);
    }
}
