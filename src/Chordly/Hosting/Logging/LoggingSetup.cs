using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Logging.Console;

namespace Chordly.Hosting.Logging;

/// <summary>
/// Console logging for an operator who watches the server: one line per tool call with a timestamp, and the per-request
/// chatter of ASP.NET Core, the MCP library and the Discord client turned down so the tool lines stand out. Every default is a
/// plain configuration value, so it can be raised again (for example <c>Logging__LogLevel__NetCord=Debug</c> to see each Discord
/// request, or <c>Logging__LogLevel__Chordly.Tools=Warning</c> to hear only about failures).
/// </summary>
internal static class LoggingSetup
{
    /// <summary>Lowest-priority defaults: appsettings and environment variables still win.</summary>
    /// <param name="configuration">The configuration builder.</param>
    /// <returns>The same builder.</returns>
    public static IConfigurationBuilder AddDiscordLogDefaults(this IConfigurationBuilder configuration)
    {
        configuration.Sources.Insert(0, new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                ["Logging:LogLevel:Default"] = "Information",
                ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning",
                ["Logging:LogLevel:Microsoft.Hosting.Lifetime"] = "Information",
                ["Logging:LogLevel:ModelContextProtocol"] = "Warning",
                // Chordly's stdio transport stands in for the library's, and is as quiet.
                ["Logging:LogLevel:Chordly.Hosting.Stdio"] = "Warning",
                // The library prints a stack trace for every tool that reports an error; the tool-call log already says what happened.
                ["Logging:LogLevel:ModelContextProtocol.Server.McpServer"] = "Critical",
                // NetCord logs every request at Debug and each rate-limit wait at Warning, which is the one an operator wants.
                ["Logging:LogLevel:NetCord"] = "Warning",
            },
        });
        return configuration;
    }

    /// <summary>Timestamped single-line console output. With <paramref name="toStandardError"/> every line goes to stderr, because stdout carries the MCP protocol.</summary>
    /// <param name="logging">The logging builder.</param>
    /// <param name="toStandardError">True to write to standard error.</param>
    /// <returns>The same builder.</returns>
    public static ILoggingBuilder AddDiscordConsole(this ILoggingBuilder logging, bool toStandardError)
    {
        logging.ClearProviders();
        return logging.AddConsole(options =>
        {
            options.FormatterName = ConsoleLineFormatter.Name;
            if (toStandardError)
            {
                options.LogToStandardErrorThreshold = LogLevel.Trace;
            }
        }).AddConsoleFormatter<ConsoleLineFormatter, ConsoleFormatterOptions>();
    }
}
