using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// When the live run's requests stop: with the test, but not while something is put back. A run that is cancelled still has to leave
/// the server and the bot as they were.
/// </summary>
internal static class LiveStop
{
    private static readonly AsyncLocal<bool> s_puttingBack = new();

    /// <summary>What a request is to stop with.</summary>
    public static CancellationToken Token => s_puttingBack.Value ? CancellationToken.None : TestContext.Current.CancellationToken;

    /// <summary>Does steps that put something back. Nothing in them stops when the test is cancelled.</summary>
    /// <param name="steps">The steps.</param>
    public static async Task PutBackAsync(Func<Task> steps)
    {
        s_puttingBack.Value = true; // for these steps only: what an async method sets here is not seen by its caller
        await steps();
    }

    /// <summary>Whether a request to Discord failed on its own: refused, also for a limit, lost, or not answered in time, and not cancelled by the test.</summary>
    /// <param name="exception">What was thrown.</param>
    /// <returns>True when the rest of the run can go on.</returns>
    public static bool IsFailedRequest(Exception exception)
        => exception is RestException or RestRateLimitedException or HttpRequestException || (exception is OperationCanceledException && !Token.IsCancellationRequested);
}
