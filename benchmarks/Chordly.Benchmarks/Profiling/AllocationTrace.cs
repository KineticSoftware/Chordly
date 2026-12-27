using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers;

namespace Chordly.Benchmarks.Profiling;

/// <summary>The allocation samples of one trace, added up by who allocated, what and where.</summary>
internal sealed partial class AllocationTrace
{
    private const int AllocationSampledEvent = 303;
    private const double MeanSampleDistance = 100 * 1024;
    private const int Rows = 15;

    private readonly Dictionary<string, double> _components = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _sites = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _ownSites = new(StringComparer.Ordinal);
    private double _total;

    public int Count { get; private set; }

    public static AllocationTrace Read(string nettrace)
    {
        var etlx = TraceLog.CreateFromEventPipeDataFile(nettrace);
        var result = new AllocationTrace();
        using (var log = new TraceLog(etlx))
        {
            foreach (var data in log.Events)
            {
                if ((int)data.ID == AllocationSampledEvent && data.ProviderGuid == ClrTraceEventParser.ProviderGuid)
                {
                    result.Add(data);
                }
            }
        }

        File.Delete(etlx);
        return result;
    }

    public void AppendReport(StringBuilder text, long bytesPerCall)
    {
        AppendTable(text, "Who allocated (the nearest frame outside the .NET base libraries)", _components, bytesPerCall);
        AppendTable(text, "Types", _types, bytesPerCall);
        AppendTable(text, "Allocation sites", _sites, bytesPerCall);
        AppendTable(text, "Nearest Chordly method on the stack", _ownSites, bytesPerCall);
    }

    private void Add(TraceEvent data)
    {
        // Payload: kind (u32), CLR instance (u16), type ID (pointer), type name (UTF-16, null-ended), address (pointer), size (u64).
        var payload = data.EventData().AsSpan();
        var name = payload[(6 + data.PointerSize)..];
        var length = 0;
        while (BitConverter.ToChar(name[length..]) != '\0')
        {
            length += 2;
        }

        var type = Encoding.Unicode.GetString(name[..length]);
        var size = BitConverter.ToUInt64(name[(length + 2 + data.PointerSize)..]);

        string component = "runtime", site = "(no managed frame)", own = "(none: library or transport code)";
        var foundSite = false;
        for (var frame = data.CallStack(); frame is not null; frame = frame.Caller)
        {
            var module = frame.CodeAddress.ModuleName;
            if (module.StartsWith("Microsoft.Diagnostics", StringComparison.Ordinal))
            {
                return; // the profiler reading its own events
            }

            if (module.StartsWith("System.", StringComparison.Ordinal) || frame.CodeAddress.Method is not { } method)
            {
                continue;
            }

            if (!foundSite)
            {
                (component, site, foundSite) = (module, Readable(method.FullMethodName), true);
            }

            if (module == "Chordly")
            {
                own = Readable(method.FullMethodName);
                break;
            }
        }

        // A sample stands for more than its own size: the smaller the object, the less likely it was to be picked.
        var bytes = size / (1 - Math.Exp(-(size / MeanSampleDistance)));
        Count++;
        _total += bytes;
        Sum(_components, component, bytes);
        Sum(_types, type, bytes);
        Sum(_sites, $"{type} in {component}!{site}", bytes);
        Sum(_ownSites, own, bytes);
    }

    private static void Sum(Dictionary<string, double> totals, string key, double bytes)
        => totals[key] = totals.GetValueOrDefault(key) + bytes;

    private void AppendTable(StringBuilder text, string title, Dictionary<string, double> totals, long bytesPerCall)
    {
        text.Append("### ").Append(title).Append("\n\n| Share | About bytes a call | What |\n| ---: | ---: | --- |\n");
        foreach (var (key, bytes) in totals.OrderByDescending(p => p.Value).Take(Rows))
        {
            var share = bytes / _total;
            text.Append(CultureInfo.InvariantCulture, $"| {share:P1} | {share * bytesPerCall:N0} | `{key}` |\n");
        }

        text.Append('\n');
    }

    /// <summary>Turns the compiler's names for async methods and lambdas back into something a person can find.</summary>
    private static string Readable(string method)
    {
        var name = StateMachine().Replace(method, ".$1");
        var arguments = name.IndexOf('(', StringComparison.Ordinal);
        return arguments < 0 ? name : name[..arguments];
    }

    [GeneratedRegex(@"\+<(\w+)>d(?:__\d+)?(?:`\d+(?:\[[^\]]*\])?)?\.MoveNext")]
    private static partial Regex StateMachine();
}
