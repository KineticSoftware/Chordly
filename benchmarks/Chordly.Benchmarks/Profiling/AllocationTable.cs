using System.Text.Json;

namespace Chordly.Benchmarks.Profiling;

/// <summary>
/// The command behind the table CI puts on a pull request: bytes a call for every scenario, beside another build's when given. No
/// sampling and no timings, which a shared runner cannot measure well.
/// </summary>
internal static class AllocationTable
{
    public static async Task RunAsync(string[] args)
    {
        if (args.Length % 2 != 0)
        {
            throw new ArgumentException($"{args[^1]} has no value, or is not an option. The options are --json, --baseline and --markdown, each with a file.");
        }

        string? json = null, baseline = null, markdown = null;
        for (var i = 0; i < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--json": json = args[i + 1]; break;
                case "--baseline": baseline = args[i + 1]; break;
                case "--markdown": markdown = args[i + 1]; break;
                default: throw new ArgumentException($"Unknown option {args[i]}. The options are --json, --baseline and --markdown, each with a file.");
            }
        }

        var bytes = new Dictionary<string, long>(StringComparer.Ordinal);
        await Measurement.ForEachAsync([], async measured => bytes[measured.Name] = await Measurement.BytesPerCallAsync(measured));

        // No baseline file means the other build had nothing to measure with, so the table stands alone.
        var before = baseline is not null && File.Exists(baseline)
            ? JsonSerializer.Deserialize<Dictionary<string, long>>(await File.ReadAllTextAsync(baseline))
            : null;
        var table = AllocationReport.Markdown(bytes, before);
        Console.WriteLine(table);
        if (json is not null)
        {
            await File.WriteAllTextAsync(json, JsonSerializer.Serialize(bytes));
        }

        if (markdown is not null)
        {
            await File.WriteAllTextAsync(markdown, table);
        }
    }
}
