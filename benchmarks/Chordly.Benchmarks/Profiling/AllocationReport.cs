using System.Globalization;
using System.Text;

namespace Chordly.Benchmarks.Profiling;

/// <summary>
/// Writes the bytes a call of every scenario as a Markdown table. It uses nothing else in this project, because the unit tests
/// compile this file into their own assembly.
/// </summary>
internal static class AllocationReport
{
    /// <summary>The table for one build, with the change against another build when there is one.</summary>
    /// <param name="now">Bytes a call by scenario, in the order to show them.</param>
    /// <param name="before">The same for the build to compare with, or null when it could not be measured.</param>
    /// <returns>The Markdown.</returns>
    public static string Markdown(IReadOnlyDictionary<string, long> now, IReadOnlyDictionary<string, long>? before)
    {
        var text = new StringBuilder("### Allocations\n\nBytes allocated by the server for one call, against canned Discord answers.\n\n")
            .Append(before is null ? "| Scenario | Bytes a call |\n| --- | ---: |\n" : "| Scenario | Bytes a call | Base | Change |\n| --- | ---: | ---: | ---: |\n");
        foreach (var (name, bytes) in now)
        {
            text.Append(CultureInfo.InvariantCulture, $"| `{name}` | {bytes:N0} |");
            if (before is not null)
            {
                AppendChange(text, bytes, before.GetValueOrDefault(name));
            }

            text.Append('\n');
        }

        if (before is null)
        {
            return text.Append("\nNo figures from the base branch to compare with.\n").ToString();
        }

        foreach (var (name, was) in before)
        {
            if (!now.ContainsKey(name))
            {
                text.Append(CultureInfo.InvariantCulture, $"| `{name}` | | {was:N0} | removed |\n");
            }
        }

        return text.ToString();
    }

    /// <summary>Adds the base figure and the change against it.</summary>
    /// <param name="text">The text the cells are added to.</param>
    /// <param name="now">Bytes a call in this build.</param>
    /// <param name="was">Bytes a call in the other build, or 0 when it has no such scenario.</param>
    private static void AppendChange(StringBuilder text, long now, long was)
    {
        if (was <= 0)
        {
            text.Append(" | new |");
            return;
        }

        text.Append(CultureInfo.InvariantCulture, $" {was:N0} | {now - was:+#,0;-#,0;0} ({(now - was) / (double)was:+0.0%;-0.0%;0.0%}) |");
    }
}
