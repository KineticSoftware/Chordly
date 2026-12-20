using Chordly.Hosting.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;

namespace Chordly.Tests.Hosting.Logging;

/// <summary>How console log lines are written.</summary>
public class ConsoleLineFormatterTests
{
    private static string Format(LogLevel level, string category, string message, Exception? exception = null)
    {
        using StringWriter writer = new();
        new ConsoleLineFormatter().Write(new LogEntry<string>(level, category, new EventId(1), message, exception, (state, _) => state), null, writer);
        return writer.ToString();
    }

    [Theory]
    [InlineData(LogLevel.Trace, "TRACE ")]
    [InlineData(LogLevel.Debug, "DEBUG ")]
    [InlineData(LogLevel.Information, "INFO  ")]
    [InlineData(LogLevel.Warning, "WARN  ")]
    [InlineData(LogLevel.Error, "ERROR ")]
    [InlineData(LogLevel.Critical, "FATAL ")]
    public void Each_level_has_a_fixed_width_label(LogLevel level, string label)
        => Assert.Matches($@"^\d\d:\d\d:\d\d {label}\[Startup\] hello\r?\n$", Format(level, "Chordly.Startup", "hello"));

    [Fact]
    public void Tool_call_lines_have_no_category_in_front()
        => Assert.Matches(@"^\d\d:\d\d:\d\d INFO  get_members read\r?\n$", Format(LogLevel.Information, ToolCallLog.Category, "get_members read"));

    [Fact]
    public void An_exception_adds_its_type_and_one_line_message()
    {
        var line = Format(LogLevel.Error, "X.Y", "failed", new InvalidOperationException("one\ntwo"));

        Assert.Contains("[Y] failed InvalidOperationException: one two", line, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_entry_with_no_exception_writes_nothing()
    {
        using StringWriter writer = new();
        new ConsoleLineFormatter().Write(new LogEntry<string>(LogLevel.Information, "X", new EventId(1), "", null, (_, _) => null!), null, writer);

        Assert.Equal(string.Empty, writer.ToString());
    }

    [Theory]
    [InlineData("Microsoft.Hosting.Lifetime", "Lifetime")]
    [InlineData("Chordly.Startup", "Startup")]
    [InlineData("Plain", "Plain")]
    public void A_category_is_shortened_to_its_last_part(string category, string expected)
        => Assert.Equal(expected, ConsoleLineFormatter.ShortName(category));

    [Theory]
    [InlineData("Microsoft.Hosting.Lifetime", "Lifetime")]
    [InlineData("Chordly.Startup", "Startup")]
    [InlineData("Plain", "Plain")]
    public void Logger_names_are_shortened(string category, string expected)
        => Assert.Equal(expected, ConsoleLineFormatter.ShortName(category));

    [Fact]
    public void Console_defaults_quiet_the_frameworks_but_stay_overridable()
    {
        var quiet = new ConfigurationBuilder().AddDiscordLogDefaults().Build();
        Assert.Equal("Warning", quiet["Logging:LogLevel:Microsoft.AspNetCore"]);
        Assert.Equal("Warning", quiet["Logging:LogLevel:ModelContextProtocol"]);
        Assert.Equal("Warning", quiet["Logging:LogLevel:NetCord"]);
        Assert.Equal("Critical", quiet["Logging:LogLevel:ModelContextProtocol.Server.McpServer"]);

        var loud = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:NetCord"] = "Debug" })
            .AddDiscordLogDefaults()
            .Build();
        Assert.Equal("Debug", loud["Logging:LogLevel:NetCord"]);
    }
}
