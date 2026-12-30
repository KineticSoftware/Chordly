using ModelContextProtocol.Client;

namespace Chordly.Tests.Live;

/// <summary>The part of the run that starts servers with other settings and holds them to what those settings promise.</summary>
internal sealed partial class LiveRun
{
    /// <summary>ID of the test server.</summary>
    public string GuardedServerId => _guildId;

    /// <summary>What one more server process is started with: as the first, with some settings changed.</summary>
    /// <param name="dataDirectory">Where it keeps its own data.</param>
    /// <param name="settings">The settings that differ; one with no value is taken away.</param>
    /// <returns>The variables.</returns>
    public Dictionary<string, string?> EnvironmentWith(string dataDirectory, params (string Name, string? Value)[] settings)
        => EnvironmentWith(EnvironmentFor(_guildId, dataDirectory, preview: false, TokenFile), settings);

    /// <summary>Some variables with some of them changed.</summary>
    /// <param name="environment">The variables, which are changed in place.</param>
    /// <param name="settings">The settings that differ; one with no value is taken away.</param>
    /// <returns>The variables.</returns>
    internal static Dictionary<string, string?> EnvironmentWith(Dictionary<string, string?> environment, (string Name, string? Value)[] settings)
    {
        foreach (var (name, value) in settings)
        {
            environment[name] = value;
        }

        return environment;
    }

    /// <summary>Starts one more server over stdio.</summary>
    /// <param name="name">What it is called in the client's own messages.</param>
    /// <param name="settings">The settings that differ from the first server's.</param>
    /// <param name="options">What the client can do, or null for the usual.</param>
    /// <param name="prepare">Puts files into its data folder before the start, or null.</param>
    /// <returns>The server, for the caller to dispose.</returns>
    public Task<LiveServer> ServeAsync(string name, (string Name, string? Value)[] settings, McpClientOptions? options = null, Action<string>? prepare = null)
        => LiveServer.StartAsync(name, data => EnvironmentWith(data, settings), options, prepare);

    /// <summary>Runs Chordly for one of its commands, with the settings of the first server but for some.</summary>
    /// <param name="arguments">The command line.</param>
    /// <param name="settings">The settings that differ.</param>
    /// <returns>How it ended.</returns>
    public Task<LiveExit> CommandAsync(string[] arguments, params (string Name, string? Value)[] settings)
        => LiveProcess.RunChordlyAsync(arguments, EnvironmentWith(_dataDirectory, settings));

    /// <summary>Makes a call that Chordly itself must stop.</summary>
    /// <param name="client">The server to call, or null for the first one.</param>
    /// <param name="call">The call, with what the refusal must say.</param>
    public async Task StoppedAsync(McpClient? client, LiveCall call)
    {
        var (isError, text) = await RawAsync(client ?? _live, call.Tool, call.Arguments);
        var problem = LiveGuards.StoppedProblem(isError, text, call.Expected);
        Check(call.Tool, call.Step, problem is null, problem ?? string.Empty);
    }

    /// <summary>Makes a call to another server that is expected to work.</summary>
    /// <param name="client">The server to call.</param>
    /// <param name="call">The call, with what the answer must hold.</param>
    public async Task AnswersAsync(McpClient client, LiveCall call)
    {
        var (isError, text) = await RawAsync(client, call.Tool, call.Arguments);
        var missing = Missing(text, call.Expected);
        Check(call.Tool, call.Step, !isError && missing is null, isError ? text : $"The answer does not hold \"{missing}\".");
    }

    /// <summary>Makes a change in preview mode, then looks on Discord whether it happened.</summary>
    /// <param name="held">The change and the read.</param>
    public async Task HeldBackAsync(LiveHeld held)
    {
        var (isError, text) = await RawAsync(_preview, held.Change.Tool, held.Change.Arguments);
        var problem = LiveGuards.StoppedProblem(isError, text, held.Change.Expected);
        if (problem is null)
        {
            var read = await RawAsync(_live, held.Read.Tool, held.Read.Arguments);
            problem = LiveGuards.ChangedProblem(held, read.IsError, read.Text);
        }

        Check(held.Change.Tool, held.Change.Step, problem is null, problem ?? string.Empty);
    }
}
