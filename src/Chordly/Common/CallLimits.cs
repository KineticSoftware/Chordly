using Chordly.Hosting.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace Chordly.Common;

/// <summary>
/// Puts a time limit on every tool call. NetCord waits out a Discord rate limit and retries with no cap (see FINDINGS F-017),
/// so without a limit a persistent 429 would leave the caller waiting until it gave up. When the limit is reached the token
/// the tool received is cancelled, which stops the wait, and the caller gets a clear retryable error.
/// </summary>
internal static class CallLimits
{
    internal const int DefaultSeconds = 120;

    /// <summary>Adds a filter that cancels a tool call that runs longer than the configured time and answers with an error saying so; zero switches the limit off.</summary>
    /// <param name="builder">The MCP server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder WithDiscordCallLimits(this IMcpServerBuilder builder)
        => builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
        {
            var seconds = context.Services?.GetService<IOptions<ChordlyOptions>>()?.Value.ToolCallTimeoutSeconds ?? DefaultSeconds;
            if (seconds <= 0)
            {
                return await next(context, cancellationToken);
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(seconds));

            CallToolResult result;
            try
            {
                result = await next(context, limit.Token);
            }
            catch (OperationCanceledException) when (TimedOut(limit, cancellationToken))
            {
                return TimeoutResult(seconds);
            }

            // The SDK turns an exception inside a tool into an error result, so a timeout can also arrive that way.
            return result.IsError == true && TimedOut(limit, cancellationToken) ? TimeoutResult(seconds) : result;
        }));

    /// <summary>Whether a call was cancelled by the time limit rather than by the client.</summary>
    /// <param name="limit">The source that cancels at the time limit.</param>
    /// <param name="caller">The client's cancellation token.</param>
    /// <returns>True when only the limit was triggered.</returns>
    private static bool TimedOut(CancellationTokenSource limit, CancellationToken caller)
        => limit.IsCancellationRequested && !caller.IsCancellationRequested;

    /// <summary>The error result for a call that ran out of time.</summary>
    /// <param name="seconds">The time limit that was exceeded.</param>
    /// <returns>The result, marked as an error.</returns>
    internal static CallToolResult TimeoutResult(int seconds) => new()
    {
        IsError = true,
        Content =
        [
            new TextContentBlock
            {
                Text = $"Discord did not complete the request within {seconds}s, most likely because the bot is being rate limited, so the call was abandoned. " +
                       "Try again shortly. If this was a write (send, edit, delete, create), check the result before repeating it because it may have gone through.",
            },
        ],
    };
}
