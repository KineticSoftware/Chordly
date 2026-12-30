using System.Diagnostics;
using Chordly.Hosting;
using ModelContextProtocol.Client;

namespace Chordly.Tests.Live;

/// <summary>What the steps with a second bot need besides the common checks.</summary>
internal sealed partial class LiveRun
{
    /// <summary>ID of the test server.</summary>
    internal string ServerId => _guildId;

    /// <summary>The test bot as one of two that call the tools.</summary>
    /// <param name="pause">The measure of every wait.</param>
    /// <returns>The caller.</returns>
    public LiveActor TestBot(TimeSpan pause) => new(this, _live, pause);

    /// <summary>Keeps a line that was judged elsewhere.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="outcome">What happened.</param>
    /// <param name="note">What the report says of it.</param>
    public void Note(string tool, string step, Outcome outcome, string note) => Record(tool, step, outcome, note);

    /// <summary>A run that only keeps lines and calls a server that is already there, to rehearse steps without Discord.</summary>
    /// <param name="client">A client of the server.</param>
    /// <param name="guildId">ID of the made-up server.</param>
    /// <returns>The run. The client stays the caller's to dispose of.</returns>
    internal static LiveRun ForSteps(McpClient client, string guildId) => new(client, client, dataDirectory: string.Empty) { _guildId = guildId };

    /// <summary>Starts Chordly as the member bot.</summary>
    /// <param name="token">The member bot's token.</param>
    /// <param name="settings">Settings that differ from those of the other servers.</param>
    /// <returns>A client of the server, which ends with it.</returns>
    public Task<McpClient> StartMemberAsync(string token, params (string Name, string? Value)[] settings)
        => ConnectAsync("chordly-member", EnvironmentForMember(_guildId, Path.Combine(_dataDirectory, "member"), token, settings));

    /// <summary>Runs <c>--doctor</c> as the member bot.</summary>
    /// <param name="token">The member bot's token.</param>
    /// <param name="settings">Settings that differ from those of the other servers.</param>
    /// <returns>The exit code and what it wrote, which names the server and must not be shown.</returns>
    public async Task<(int Code, string Text)> DoctorAsync(string token, params (string Name, string? Value)[] settings)
    {
        var start = new ProcessStartInfo("dotnet", [typeof(ServiceCollectionExtensions).Assembly.Location, "--doctor"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var (name, value) in EnvironmentForMember(_guildId, Path.Combine(_dataDirectory, "doctor"), token, settings))
        {
            start.Environment.Remove(name);
            if (value is not null)
            {
                start.Environment[name] = value;
            }
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The doctor did not start.");
        process.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token);
            await error;
            await process.WaitForExitAsync(limit.Token);
            return (process.ExitCode, output);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>What a server that is the member bot is started with.</summary>
    /// <param name="guildId">The only server it may act in.</param>
    /// <param name="dataDirectory">Where it keeps its own data.</param>
    /// <param name="token">The member bot's token.</param>
    /// <param name="settings">Settings that differ from those of the other servers.</param>
    /// <returns>The variables; one with no value is taken away from the process.</returns>
    internal static Dictionary<string, string?> EnvironmentForMember(string guildId, string dataDirectory, string token, params (string Name, string? Value)[] settings)
    {
        var environment = EnvironmentFor(guildId, dataDirectory, preview: false, tokenFile: null);
        environment["CHORDLY_DISCORD_TOKEN"] = token;
        // The test bot's token must not win over the member bot's, wherever it is set.
        environment["CHORDLY_DISCORD_TOKEN_FILE"] = null;
        environment["Discord__Token"] = null;
        environment[LiveAccounts.MemberVariable] = null;
        environment[LiveAccounts.BanVariable] = null;
        foreach (var (name, value) in settings)
        {
            environment[name] = value;
        }

        return environment;
    }
}
