using System.Diagnostics;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Live;

/// <summary>
/// One of two bots that call the tools in turn. What an answer lacks is reported without the answer, which can name the server's
/// members.
/// </summary>
/// <param name="run">Keeps the lines of the report.</param>
/// <param name="client">A Chordly server that runs with the bot's token.</param>
/// <param name="pause">
/// The measure of every wait: a quarter of it before each call, because Discord's rate limits are tight on some routes, and at most twice
/// as long before a call is made again. A rehearsal needs none.
/// </param>
internal sealed partial class LiveActor(LiveRun run, McpClient client, TimeSpan pause)
{
    /// <summary>How many waits of twice the pause a read goes on for, for what Discord shows only after a moment.</summary>
    private const int Waits = 14;

    /// <summary>Calls a tool without a line in the report.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <returns>Whether it ended in an error, and the text.</returns>
    public async Task<(bool IsError, string Text)> CallAsync(string tool, params (string Name, object? Value)[] arguments)
    {
        var from = Stopwatch.GetTimestamp();
        await Task.Delay(pause / 4, LiveStop.Token);
        run.Times.Paused(Stopwatch.GetElapsedTime(from));
        arguments = await run.WithServerAsync(tool, arguments);
        from = Stopwatch.GetTimestamp();
        var result = await client.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value), cancellationToken: LiveStop.Token);
        run.Times.Called(Stopwatch.GetElapsedTime(from));
        if (result.IsError != true)
        {
            run.Coverage.Used(tool, arguments);
        }

        return (result.IsError == true, string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
    }

    /// <summary>Calls a tool that must work and whose answer must hold some texts.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>The answer, or null when it was not as expected.</returns>
    public async Task<string?> ShowsAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await CallAsync(tool, arguments);
        return Keep(tool, step, JudgeAnswer(isError, text, expected, []), text);
    }

    /// <summary>As <see cref="ShowsAsync"/>, asking again for a while.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>The answer, or null when it was never as expected.</returns>
    public Task<string?> ShowsSoonAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
        => SoonAsync(tool, step, expected, [], arguments);

    /// <summary>As <see cref="ShowsSoonAsync"/>, for an answer that must hold some texts and no longer hold others.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold.</param>
    /// <param name="unwanted">The texts it must not hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>The answer, or null when it was never as expected.</returns>
    public async Task<string?> SoonAsync(string tool, string step, string[] expected, string[] unwanted, params (string Name, object? Value)[] arguments)
    {
        arguments = await run.WithServerAsync(tool, arguments); // once, so that every try is the same call
        LivePatience patience = new(Waits, pause * 2);
        while (true)
        {
            var (isError, text) = await CallAsync(tool, arguments);
            var judged = JudgeAnswer(isError, text, expected, unwanted);
            if (judged.Outcome == Outcome.Passed || !await patience.WaitAsync())
            {
                return Keep(tool, step, judged, text);
            }
        }
    }

    /// <summary>Calls a tool that Discord is meant to refuse for a reason that is not a permission.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="why">Why the refusal is meant to happen, for the report.</param>
    /// <param name="expected">The texts the error must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task RefusedAsync(string tool, string step, string why, string[] expected, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await CallAsync(tool, arguments);
        var (outcome, note) = LiveRun.JudgeRefusal(isError, text, why, expected);
        run.Note(tool, step, outcome, note);
    }

    /// <summary>Calls a tool that Discord is meant to refuse for want of a permission, which Chordly's error must name.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="why">Why the refusal is meant to happen, for the report.</param>
    /// <param name="label">The permission, as Chordly writes it.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>Whether it was refused as expected.</returns>
    public async Task<bool> LacksPermissionAsync(string tool, string step, string why, string label, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await CallAsync(tool, arguments);
        var (outcome, note) = JudgeLack(isError, text, why, label);
        run.Note(tool, step, outcome, note);
        return outcome == Outcome.Expected;
    }

    /// <summary>What an answer means to a call that must work.</summary>
    /// <param name="isError">Whether the call ended in an error.</param>
    /// <param name="text">The text of the answer.</param>
    /// <param name="expected">The texts it must hold.</param>
    /// <param name="unwanted">The texts it must not hold.</param>
    /// <returns>The outcome, and a note that holds nothing of an answer that is not an error.</returns>
    internal static (Outcome Outcome, string Note) JudgeAnswer(bool isError, string text, string[] expected, string[] unwanted)
    {
        var error = isError ? text : LiveRun.RefusedPart(text);
        return error is not null ? (Refusal().IsMatch(error) ? Outcome.NoPermission : Outcome.Failed, error)
            : LiveRun.Missing(text, expected) is { } missing ? (Outcome.Failed, $"The answer does not hold \"{missing}\".")
            : Array.Find(unwanted, part => text.Contains(part, StringComparison.Ordinal)) is { } found ? (Outcome.Failed, $"The answer still holds \"{found}\".")
            : (Outcome.Passed, string.Empty);
    }

    /// <summary>
    /// What an answer means to a call made without a permission it needs. Discord uses two errors for that, 50013 and 50001
    /// (F-019), and does not document which one a route gives, so both are right here. What is held to is that Chordly's error
    /// names the permission.
    /// </summary>
    /// <param name="isError">Whether the call ended in an error.</param>
    /// <param name="text">The text of the answer. One part of it may have been refused instead of the whole call.</param>
    /// <param name="why">Why the refusal is meant to happen.</param>
    /// <param name="label">The permission, as Chordly writes it.</param>
    /// <returns>The outcome and the note.</returns>
    internal static (Outcome Outcome, string Note) JudgeLack(bool isError, string text, string why, string label)
    {
        var error = isError ? text : LiveRun.RefusedPart(text);
        if (error is null)
        {
            return (Outcome.Failed, $"Discord did not refuse this without {label}.");
        }

        var code = Refusal().Match(error) is { Success: true } refused ? refused : UnknownInvite().Match(error);
        if (!code.Success)
        {
            return (Outcome.Failed, $"This is not the refusal of a missing permission: {error}");
        }

        return Names(error, label)
            ? (Outcome.Expected, $"This is meant to happen: {why} Discord answered {code.Groups[1].Value}, and the tool's error names {label}.")
            : (Outcome.Failed, $"Discord answered {code.Groups[1].Value}, and the tool's error does not name {label}.");
    }

    /// <summary>Whether Chordly's list of what a tool needs has a permission in it.</summary>
    /// <param name="error">The text of the error.</param>
    /// <param name="label">The permission.</param>
    /// <returns>True when it does.</returns>
    internal static bool Names(string error, string label)
        => Needs().Match(error) is { Success: true } needs
            && needs.Groups[1].Value.Split([", ", " (also ", " in some cases)"], StringSplitOptions.TrimEntries).Contains(label, StringComparer.Ordinal);

    private string? Keep(string tool, string step, (Outcome Outcome, string Note) judged, string text)
    {
        run.Note(tool, step, judged.Outcome, judged.Note);
        return judged.Outcome == Outcome.Passed ? text : null;
    }

    /// <summary>What Discord says of an invite the bot may not delete.</summary>
    [GeneratedRegex(@"Discord error (10006)\b")]
    private static partial Regex UnknownInvite();

    [GeneratedRegex(@"Discord error (50013|50001)\b")]
    private static partial Regex Refusal();

    [GeneratedRegex(@"\b(?:needs|may need): ([^.]+)\.")]
    private static partial Regex Needs();
}
