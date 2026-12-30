using System.Diagnostics;
using Chordly.Hosting;

namespace Chordly.Tests.Live;

/// <summary>
/// A program the live run starts for itself: Chordly with other settings or another command, or Docker. It ends with the object, so
/// none is left behind, and what it writes is kept in memory and never printed.
/// </summary>
internal sealed class LiveProcess : IAsyncDisposable
{
    private static readonly TimeSpan s_limit = TimeSpan.FromMinutes(2);

    private readonly Process _process;

    private LiveProcess(Process process) => _process = process;

    /// <summary>Every line the program wrote, on either stream.</summary>
    public LiveLog Log { get; } = new();

    /// <summary>Whether the program is still running.</summary>
    public bool IsRunning => !_process.HasExited;

    /// <summary>Starts Chordly and leaves it running.</summary>
    /// <param name="arguments">Its command line.</param>
    /// <param name="environment">What it is started with over the environment of the test; a variable with no value is taken away.</param>
    /// <returns>The process, which ends when it is disposed.</returns>
    public static LiveProcess StartChordly(string[] arguments, IReadOnlyDictionary<string, string?> environment)
    {
        var process = new LiveProcess(new Process { StartInfo = StartInfo("dotnet", [ChordlyPath, .. arguments], environment) });
        process._process.OutputDataReceived += process.Keep;
        process._process.ErrorDataReceived += process.Keep;
        process._process.Start();
        process._process.StandardInput.Close();
        process._process.BeginOutputReadLine();
        process._process.BeginErrorReadLine();
        return process;
    }

    /// <summary>Runs Chordly until it ends by itself.</summary>
    /// <param name="arguments">Its command line.</param>
    /// <param name="environment">What it is started with over the environment of the test; a variable with no value is taken away.</param>
    /// <returns>The exit code and what it wrote.</returns>
    public static Task<LiveExit> RunChordlyAsync(string[] arguments, IReadOnlyDictionary<string, string?> environment)
        => RunAsync("dotnet", [ChordlyPath, .. arguments], environment);

    /// <summary>Runs a program until it ends by itself.</summary>
    /// <param name="file">The program.</param>
    /// <param name="arguments">Its command line.</param>
    /// <param name="environment">What it is started with over the environment of the test; a variable with no value is taken away.</param>
    /// <returns>The exit code and what it wrote.</returns>
    /// <exception cref="TimeoutException">It did not end in time. It has been stopped.</exception>
    public static async Task<LiveExit> RunAsync(string file, string[] arguments, IReadOnlyDictionary<string, string?> environment)
    {
        await using var running = new LiveProcess(new Process { StartInfo = StartInfo(file, arguments, environment) });
        var process = running._process;
        process.Start();
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(s_limit);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("A program did not end in time.");
        }

        return new LiveExit(process.ExitCode, await output, await error);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync(CancellationToken.None);
            }
        }
        catch (InvalidOperationException)
        {
            // It was never started, or it ended by itself just now.
        }

        _process.Dispose();
    }

    private static string ChordlyPath => typeof(ServiceCollectionExtensions).Assembly.Location;

    private static ProcessStartInfo StartInfo(string file, string[] arguments, IReadOnlyDictionary<string, string?> environment)
    {
        var start = new ProcessStartInfo(file, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var (name, value) in environment)
        {
            if (value is null)
            {
                start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        return start;
    }

    private void Keep(object sender, DataReceivedEventArgs received)
    {
        if (received.Data is { } line)
        {
            Log.Add(line);
        }
    }
}

/// <summary>How a program ended.</summary>
/// <param name="Code">The exit code.</param>
/// <param name="Output">What it wrote to standard output.</param>
/// <param name="Error">What it wrote to standard error.</param>
internal sealed record LiveExit(int Code, string Output, string Error);
