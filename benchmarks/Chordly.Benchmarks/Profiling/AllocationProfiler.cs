using System.Diagnostics.Tracing;
using System.Globalization;
using System.Text;
using Microsoft.Diagnostics.NETCore.Client;

namespace Chordly.Benchmarks.Profiling;

/// <summary>
/// Records where a running server allocates. Each scenario is called until the server is warm, then measured twice: exactly, for
/// bytes a call, and with the runtime's allocation sampling on, for the types and call stacks behind those bytes.
/// </summary>
internal static class AllocationProfiler
{
    private const long SampledBytes = 300L * 1024 * 1024;

    // The runtime's AllocationSampled event: on average one sample for each 100 KB allocated, with the type and the stack.
    private const long AllocationSamplingKeyword = 0x80000000000;

    public static async Task RunAsync(string[] filters, string folder)
    {
        Directory.CreateDirectory(folder);
        var summary = new StringBuilder("# Chordly allocation profile\n\n")
            .Append("Bytes a call is exact. Retained is the change of the heap after a full collection, over all the calls of the scenario.\n\n")
            .Append("| Scenario | Bytes a call | Answer bytes | Retained |\n| --- | ---: | ---: | ---: |\n");
        var details = new StringBuilder();
        await Measurement.ForEachAsync(filters, measured => ProfileAsync(measured, folder, summary, details));

        var report = Path.Combine(folder, "report.md");
        await File.WriteAllTextAsync(report, summary.Append('\n').Append(details).ToString());
        Console.WriteLine($"Report: {report}");
    }

    private static async Task ProfileAsync(MeasuredCall measured, string folder, StringBuilder summary, StringBuilder details)
    {
        var name = measured.Name;
        var heapBefore = GC.GetTotalMemory(forceFullCollection: true);
        var perCall = await Measurement.BytesPerCallAsync(measured);

        // A large call reaches the bytes to sample soon, so it needs no more calls than one round has.
        var calls = (int)Math.Clamp(SampledBytes / Math.Max(perCall, 1), measured.CallsPerRound, 100_000);

        var trace = Path.Combine(folder, name.Replace(':', '_') + ".nettrace");
        await SampleAsync(trace, async () =>
        {
            for (var i = 0; i < calls; i++)
            {
                await measured.Call();
            }
        });

        // Before the trace is read, which would count the reader's own memory.
        var retained = GC.GetTotalMemory(forceFullCollection: true) - heapBefore;
        var samples = AllocationTrace.Read(trace);

        summary.Append(CultureInfo.InvariantCulture, $"| {name} | {perCall:N0} | {measured.AnswerBytes:N0} | {retained:N0} |\n");
        details.Append(CultureInfo.InvariantCulture, $"## {name}\n\n{calls:N0} calls sampled, {samples.Count:N0} samples, {perCall:N0} bytes a call.\n\n");
        samples.AppendReport(details, perCall);
    }

    private static async Task SampleAsync(string path, Func<Task> work)
    {
        var client = new DiagnosticsClient(Environment.ProcessId);
        var provider = new EventPipeProvider("Microsoft-Windows-DotNETRuntime", EventLevel.Informational, AllocationSamplingKeyword);
        using var session = await client.StartEventPipeSessionAsync([provider], requestRundown: true, circularBufferMB: 512, CancellationToken.None);
        await using var file = File.Create(path);
        var copy = session.EventStream.CopyToAsync(file);
        await work();
        await session.StopAsync(CancellationToken.None);
        await copy;
    }
}
