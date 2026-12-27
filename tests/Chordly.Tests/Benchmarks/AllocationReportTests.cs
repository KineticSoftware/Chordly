using Chordly.Benchmarks.Profiling;

namespace Chordly.Tests.Benchmarks;

public class AllocationReportTests
{
    [Fact]
    public void Without_a_base_the_table_has_figures_only_and_says_why()
    {
        var text = AllocationReport.Markdown(new Dictionary<string, long> { ["ping"] = 2440 }, before: null);

        Assert.Contains("| Scenario | Bytes a call |\n| --- | ---: |\n| `ping` | 2,440 |\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\nNo figures from the base branch to compare with.\n", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1500, 1000, "| `call` | 1,500 | 1,000 | +500 (+50.0%) |\n")]
    [InlineData(36_856, 64_856, "| `call` | 36,856 | 64,856 | -28,000 (-43.2%) |\n")]
    [InlineData(1000, 1000, "| `call` | 1,000 | 1,000 | 0 (0.0%) |\n")]
    public void With_a_base_each_row_shows_the_change(long now, long was, string row)
    {
        var text = AllocationReport.Markdown(new Dictionary<string, long> { ["call"] = now }, new Dictionary<string, long> { ["call"] = was });

        Assert.EndsWith("| --- | ---: | ---: | ---: |\n" + row, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Scenarios_that_only_one_build_has_are_marked()
    {
        var text = AllocationReport.Markdown(new Dictionary<string, long> { ["added"] = 10 }, new Dictionary<string, long> { ["gone"] = 2000 });

        Assert.EndsWith("| `added` | 10 | | new |\n| `gone` | | 2,000 | removed |\n", text, StringComparison.Ordinal);
    }
}
