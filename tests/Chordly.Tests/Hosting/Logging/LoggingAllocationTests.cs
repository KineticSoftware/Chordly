using Chordly.Tests.Support;

namespace Chordly.Tests.Hosting.Logging;

/// <summary>Allocation budgets for the log lines written on every tool call (R-071).</summary>
public class LoggingAllocationTests
{
    [Fact]
    public void Logging_a_tool_calls_arguments_costs_little_more_than_the_line_itself()
    {
        using var typical = System.Text.Json.JsonDocument.Parse("""{"channelId":"700000000000000001","content":"hello there, this is a message of moderate length for the log","guildId":"123456789012345678"}""");
        var typicalArgs = typical.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

        // Was 1,688 bytes: a string per argument, a copy per cut, a builder and its final string. What is left is the final string and the dictionary enumerator.
        var bytes = AllocationMeter.PerHotCall(() => Chordly.Hosting.Logging.ToolCallLog.FormatArguments(typicalArgs));
        Assert.True(bytes <= 400, $"FormatArguments(3 arguments) allocated {bytes} bytes per call");
    }

    [Fact]
    public void A_huge_image_argument_is_measured_without_turning_it_into_a_string()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("{\"name\":\"x\",\"image\":\"" + new string('A', 300_000) + "\"}");
        var args = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);

        // Was 600,424 bytes: the whole image decoded to a string only to print its length.
        var bytes = AllocationMeter.PerHotCall(() => Chordly.Hosting.Logging.ToolCallLog.FormatArguments(args), 20);
        Assert.True(bytes <= 400, $"FormatArguments(300 KB image) allocated {bytes} bytes per call");
    }

    [Fact]
    public void Writing_a_log_line_allocates_nothing_for_the_time_stamp()
    {
        var formatter = new Chordly.Hosting.Logging.ConsoleLineFormatter();
        var writer = new StringWriter();
        var entry = new Microsoft.Extensions.Logging.Abstractions.LogEntry<string>(
            Microsoft.Extensions.Logging.LogLevel.Information, Chordly.Hosting.Logging.ToolCallLog.Category, default, "send_message write -> ok 12 ms, 40 chars", null, (s, _) => s);

        // Was 40 bytes per line: DateTime.ToString.
        var bytes = AllocationMeter.PerHotCall(() =>
        {
            writer.GetStringBuilder().Clear();
            formatter.Write(entry, null, writer);
        });
        Assert.Equal(0, bytes);
    }
}
