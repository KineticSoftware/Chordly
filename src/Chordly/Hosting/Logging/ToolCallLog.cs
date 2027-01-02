using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Unicode;
using System.Text;
using Chordly.Common;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ModelContextProtocol;

namespace Chordly.Hosting.Logging;

/// <summary>
/// One log line per tool call: what was called, with which arguments, whether it changed anything, how it ended and how long it
/// took. This is what an operator watching the console needs; the framework's per-request chatter is turned down in
/// <see cref="LoggingSetup"/>. Secrets never reach the log: see <see cref="FormatArguments"/>.
/// </summary>
internal static partial class ToolCallLog
{
    internal const string Category = "Chordly.Tools";

    private const int MaxValueLength = 60;
    private const int MaxArgumentsLength = 400;
    private const int MaxMessageLength = 240;

    /// <summary>
    /// Add this first so it wraps the other call filters and sees their results too (a refused or timed-out call). The arguments are
    /// put into words only for a line that the log level lets through, so a call that is not logged does not pay for them.
    /// </summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder WithDiscordCallLog(this IMcpServerBuilder builder)
        => builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
        {
            var logger = context.Services?.GetService(typeof(ILoggerFactory)) is ILoggerFactory factory ? factory.CreateLogger(Category) : null;

            // Error is the highest level written here, so when that is off nothing is.
            if (logger is null || !logger.IsEnabled(LogLevel.Error))
            {
                return await next(context, cancellationToken);
            }

            var tool = context.Params?.Name ?? "(unknown)";
            var kind = ToolKinds.Of((context.MatchedPrimitive as McpServerTool)?.ProtocolTool.Annotations);
            var started = Stopwatch.GetTimestamp();
            try
            {
                var result = await next(context, cancellationToken);
                var elapsed = ElapsedSince(started);
                if (result.IsError == true)
                {
                    if (logger.IsEnabled(LogLevel.Warning))
                    {
                        var arguments = ArgumentsOf(context.Params?.Arguments);
                        var message = Shorten(TextOf(result), MaxMessageLength);
                        Errored(logger, tool, kind, arguments, elapsed, message);
                    }
                }
                else if (logger.IsEnabled(LogLevel.Information))
                {
                    var arguments = ArgumentsOf(context.Params?.Arguments);
                    var size = TextOf(result).Length;
                    Completed(logger, tool, kind, arguments, elapsed, size);
                }

                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    var waited = ElapsedSince(started);
                    var arguments = ArgumentsOf(context.Params?.Arguments);
                    Cancelled(logger, tool, kind, arguments, waited);
                }

                throw;
            }
            catch (InputRequiredException)
            {
                // Not a failure: the call goes back to the client with a question, and comes again with the answer.
                if (logger.IsEnabled(LogLevel.Information))
                {
                    var askedAfter = ElapsedSince(started);
                    var arguments = ArgumentsOf(context.Params?.Arguments);
                    Asked(logger, tool, kind, arguments, askedAfter);
                }

                throw;
            }
            catch (McpException ex)
            {
                // A tool's own refusal or Discord error, written for the caller: an expected outcome, not a crash.
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    var refusedAfter = ElapsedSince(started);
                    var arguments = ArgumentsOf(context.Params?.Arguments);
                    var explanation = Shorten(ex.Message, MaxMessageLength);
                    Errored(logger, tool, kind, arguments, refusedAfter, explanation);
                }

                throw;
            }
            catch (Exception ex)
            {
                var failedAfter = ElapsedSince(started);
                var arguments = ArgumentsOf(context.Params?.Arguments);
                var reason = Shorten(ex.Message, MaxMessageLength);
                Failed(logger, tool, kind, arguments, failedAfter, ex.GetType().Name, reason);
                throw;
            }
        }));

    /// <summary>
    /// The arguments as they stand in the line: with a blank in front, or empty text when there are none. They are read after the call,
    /// so a value that cannot be shown must not throw: the client would be told that a change failed when it was made.
    /// </summary>
    /// <param name="arguments">The arguments the client sent, or null.</param>
    /// <returns>The text.</returns>
    internal static string ArgumentsOf(IDictionary<string, JsonElement>? arguments)
    {
        try
        {
            var shown = FormatArguments(arguments);
            return shown.Length == 0 ? shown : " " + shown;
        }
        catch (Exception)
        {
            return " (arguments not shown)";
        }
    }

    /// <summary>Whole milliseconds since a time stamp.</summary>
    /// <param name="started">The time stamp.</param>
    /// <returns>The milliseconds.</returns>
    private static long ElapsedSince(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "{Tool} {Kind}{Arguments} -> ok {Elapsed} ms, {Size} chars")]
    private static partial void Completed(ILogger logger, string tool, string kind, string arguments, long elapsed, int size);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "{Tool} {Kind}{Arguments} -> ERROR {Elapsed} ms: {Message}")]
    private static partial void Errored(ILogger logger, string tool, string kind, string arguments, long elapsed, string message);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "{Tool} {Kind}{Arguments} -> FAILED {Elapsed} ms: {Error}: {Message}")]
    private static partial void Failed(ILogger logger, string tool, string kind, string arguments, long elapsed, string error, string message);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "{Tool} {Kind}{Arguments} -> cancelled by the client after {Elapsed} ms")]
    private static partial void Cancelled(ILogger logger, string tool, string kind, string arguments, long elapsed);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "{Tool} {Kind}{Arguments} -> asked the client for input after {Elapsed} ms")]
    private static partial void Asked(ILogger logger, string tool, string kind, string arguments, long elapsed);

    /// <summary>
    /// The arguments as <c>name=value</c> pairs, each value cut to a short length so a long message or a base64 image cannot flood the
    /// console. Webhook URLs and anything named like a token, secret or password are never written.
    /// </summary>
    /// <param name="arguments">The arguments the client sent, or null.</param>
    /// <returns>The arguments as <c>name=value</c> text, or empty text when there are none.</returns>
    internal static string FormatArguments(IDictionary<string, JsonElement>? arguments)
    {
        if (arguments is not { Count: > 0 })
        {
            return string.Empty;
        }

        var text = StringBuilders.Rent();
        foreach (var (name, value) in arguments)
        {
            if (text.Length > 0)
            {
                text.Append(' ');
            }

            text.Append(name).Append('=');
            AppendValue(text, name, value);
            if (text.Length > MaxArgumentsLength)
            {
                text.Length = MaxArgumentsLength;
                text.Append('…');
                break;
            }
        }

        return StringBuilders.ToStringAndReturn(text);
    }

    /// <summary>Adds one argument's value, hiding secrets and shortening long text.</summary>
    /// <param name="text">The builder the argument is added to.</param>
    /// <param name="name">The argument's name.</param>
    /// <param name="value">The argument's value.</param>
    private static void AppendValue(StringBuilder text, string name, JsonElement value)
    {
        if (IsSecret(name))
        {
            text.Append("<hidden>");
            return;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                if (TryAppendString(text, name, value))
                {
                    break;
                }

                // Escapes (a backslash) in the text: decode it the plain way.
                var s = value.GetString() ?? string.Empty;
                if (name.Equals("image", StringComparison.OrdinalIgnoreCase))
                {
                    text.Append(CultureInfo.InvariantCulture, $"<{s.Length} chars>");
                    break;
                }

                text.Append('"').Append(Shorten(s, MaxValueLength)).Append('"');
                if (s.Length > MaxValueLength)
                {
                    text.Append(CultureInfo.InvariantCulture, $" ({s.Length} chars)");
                }

                break;
            case JsonValueKind.Array:
                var array = JsonMarshal.GetRawUtf8Value(value);
                if (Encoding.UTF8.GetCharCount(array) <= MaxValueLength)
                {
                    AppendUtf8(text, array);
                }
                else
                {
                    text.Append('[').Append(value.GetArrayLength()).Append(" items]");
                }

                break;
            case JsonValueKind.Object:
                var obj = JsonMarshal.GetRawUtf8Value(value);
                if (Encoding.UTF8.GetCharCount(obj) <= MaxValueLength)
                {
                    AppendUtf8(text, obj);
                }
                else
                {
                    text.Append("{…}");
                }

                break;
            default:
                AppendUtf8(text, JsonMarshal.GetRawUtf8Value(value));
                break;
        }
    }

    /// <summary>
    /// Writes a text argument straight from the request's own bytes, so a long message or a base64 image is never turned into a
    /// string just to be cut to 60 characters (a 300 KB image cost 600 KB per call). Only text with no escape sequence takes this
    /// way; the caller handles the rest. Leading and trailing blanks of a text longer than 256 bytes are not trimmed beyond ASCII.
    /// </summary>
    /// <param name="text">The builder the argument is added to.</param>
    /// <param name="name">The argument's name.</param>
    /// <param name="value">The string value.</param>
    /// <returns>True when the value was written; false when it holds escapes and needs the plain way.</returns>
    private static bool TryAppendString(StringBuilder text, string name, JsonElement value)
    {
        var raw = JsonMarshal.GetRawUtf8Value(value);
        var content = raw[1..^1];
        if (content.IndexOf((byte)'\\') >= 0)
        {
            return false;
        }

        var total = Encoding.UTF8.GetCharCount(content);
        if (name.Equals("image", StringComparison.OrdinalIgnoreCase))
        {
            text.Append('<').Append(total).Append(" chars>");
            return true;
        }

        Span<char> buffer = stackalloc char[256];
        int start = 0, end;
        if (content.Length <= buffer.Length)
        {
            Utf8.ToUtf16(content, buffer, out _, out end, replaceInvalidSequences: false);
            while (start < end && char.IsWhiteSpace(buffer[start]))
            {
                start++;
            }

            while (end > start && char.IsWhiteSpace(buffer[end - 1]))
            {
                end--;
            }
        }
        else
        {
            while (!content.IsEmpty && content[0] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                content = content[1..];
            }

            Utf8.ToUtf16(content, buffer[..(MaxValueLength + 1)], out _, out end, replaceInvalidSequences: false, isFinalBlock: false);
        }

        text.Append('"');
        var cut = end - start > MaxValueLength;
        foreach (var c in cut ? buffer[start..(start + MaxValueLength)] : buffer[start..end])
        {
            text.Append(c is '\u0085' or '\u2028' or '\u2029' ? ' ' : c);
        }

        if (cut)
        {
            text.Append('…');
        }

        text.Append('"');
        if (total > MaxValueLength)
        {
            text.Append(" (").Append(total).Append(" chars)");
        }

        return true;
    }

    /// <summary>Adds UTF-8 text to the builder through a stack buffer, without making a string.</summary>
    /// <param name="text">The builder.</param>
    /// <param name="utf8">The bytes to add.</param>
    private static void AppendUtf8(StringBuilder text, ReadOnlySpan<byte> utf8)
    {
        Span<char> buffer = stackalloc char[256];
        while (!utf8.IsEmpty)
        {
            var status = Utf8.ToUtf16(utf8, buffer, out var read, out var written, replaceInvalidSequences: false, isFinalBlock: true);
            text.Append(buffer[..written]);
            utf8 = utf8[read..];
            if (status is not System.Buffers.OperationStatus.DestinationTooSmall)
            {
                break;
            }
        }
    }
    /// <summary>Whether an argument holds a secret, judged by its name (token, secret, password, webhook address).</summary>
    /// <param name="name">The argument's name.</param>
    /// <returns>True when the value must not be logged.</returns>
    private static bool IsSecret(string name)
        => name.Contains("token", StringComparison.OrdinalIgnoreCase)
           || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
           || name.Contains("password", StringComparison.OrdinalIgnoreCase)
           || name.Contains("webhookurl", StringComparison.OrdinalIgnoreCase);

    /// <summary>Single line, cut to <paramref name="max"/> characters with an ellipsis.</summary>
    /// <param name="value">The text.</param>
    /// <param name="max">The most characters to keep.</param>
    /// <returns>The shortened text.</returns>
    internal static string Shorten(string value, int max)
    {
        var line = value.ReplaceLineEndings(" ").Trim();
        return line.Length <= max ? line : string.Concat(line.AsSpan(0, max), "…");
    }

    /// <summary>The text of a tool's result: all its text blocks joined.</summary>
    /// <param name="result">The tool's result.</param>
    /// <returns>The text, or empty text.</returns>
    private static string TextOf(CallToolResult result)
    {
        if (result.Content is not { Count: > 0 } content)
        {
            return string.Empty;
        }

        if (content.Count == 1 && content[0] is TextContentBlock single)
        {
            return single.Text ?? string.Empty;
        }

        StringBuilder text = new();
        foreach (var block in content)
        {
            if (block is TextContentBlock t)
            {
                text.Append(t.Text);
            }
        }

        return text.ToString();
    }
}
