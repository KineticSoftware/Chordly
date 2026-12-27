using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using Chordly.Benchmarks.Profiling;

namespace Chordly.Benchmarks;

/// <summary>
/// Runs the benchmarks; with <c>profile</c> first, the allocation profiler; with <c>allocations</c> first, only the bytes a call.
/// </summary>
internal static class BenchmarkProgram
{
    // Not top-level statements: they would make a second class named Program beside the server's own.
    private static async Task<int> Main(string[] args)
    {
        if (args is ["allocations", ..])
        {
            await AllocationTable.RunAsync(args[1..]);
            return 0;
        }

        var output = Path.Combine(RepositoryRoot(), "artifacts", "benchmarks");
        if (args is ["profile", ..])
        {
            await AllocationProfiler.RunAsync(args[1..], Path.Combine(output, "profile"));
            return 0;
        }

        // The project file sets this for the commands above; BenchmarkDotNet runs each benchmark in a process of its own.
        var fixedHeaps = Job.Default.WithEnvironmentVariable("DOTNET_GCDynamicAdaptationMode", "0").AsMutator();
        var config = DefaultConfig.Instance.WithArtifactsPath(output).AddJob(fixedHeaps);
        var summaries = BenchmarkSwitcher.FromAssembly(typeof(BenchmarkProgram).Assembly).Run(args, config);
        return summaries.Any(s => s.HasCriticalValidationErrors || s.Reports.Any(r => !r.Success)) ? 1 : 0;
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Chordly.slnx")))
            {
                return folder.FullName;
            }
        }

        return Environment.CurrentDirectory;
    }
}
