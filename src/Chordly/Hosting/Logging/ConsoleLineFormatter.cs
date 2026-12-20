using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Logging;

namespace Chordly.Hosting.Logging;

/// <summary>
/// One line per log entry: <c>11:57:09 WARN  message</c>, with the short name of the logger in front only when it is not the
/// tool-call log (whose lines are the point). The stock console formatter adds an event number to every line that nobody can use.
/// </summary>
internal sealed class ConsoleLineFormatter() : ConsoleFormatter(Name)
{
    public new const string Name = "discord";

    /// <inheritdoc/>
    public override void Write<TState>(in LogEntry<TState> entry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var message = entry.Formatter(entry.State, entry.Exception);
        if (message is null && entry.Exception is null)
        {
            return;
        }

        Span<char> time = stackalloc char[16];
        DateTime.Now.TryFormat(time, out var timeLength, "HH:mm:ss ", System.Globalization.CultureInfo.InvariantCulture);
        textWriter.Write(time[..timeLength]);
        textWriter.Write(entry.LogLevel switch
        {
            LogLevel.Trace => "TRACE ",
            LogLevel.Debug => "DEBUG ",
            LogLevel.Information => "INFO  ",
            LogLevel.Warning => "WARN  ",
            LogLevel.Error => "ERROR ",
            _ => "FATAL ",
        });

        if (entry.Category != ToolCallLog.Category)
        {
            textWriter.Write('[');
            textWriter.Write(ShortName(entry.Category));
            textWriter.Write("] ");
        }

        textWriter.Write(message);
        if (entry.Exception is { } exception)
        {
            textWriter.Write(' ');
            textWriter.Write(exception.GetType().Name);
            textWriter.Write(": ");
            textWriter.Write(exception.Message.ReplaceLineEndings(" "));
        }

        textWriter.WriteLine();
    }

    /// <summary>"Microsoft.Hosting.Lifetime" becomes "Lifetime"; "Chordly.Startup" becomes "Startup".</summary>
    /// <param name="category">The logger category.</param>
    /// <returns>The short name.</returns>
    internal static string ShortName(string category)
    {
        var dot = category.LastIndexOf('.');
        return dot < 0 ? category : category[(dot + 1)..];
    }
}
