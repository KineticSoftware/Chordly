using ModelContextProtocol.Client;

namespace Chordly.Tests.Live;

/// <summary>What the checks of the message tools need of a run.</summary>
internal sealed partial class LiveRun
{
    /// <summary>A run against a server of the unit tests, for the tests of the run's own checks.</summary>
    /// <param name="client">A client of that server, which stays the caller's to dispose of.</param>
    /// <returns>The run, which is not to be disposed of.</returns>
    internal static LiveRun ForUnitTest(McpClient client) => Rehearse(client, client, guildId: string.Empty);

    /// <summary>
    /// Calls a tool until its answer is right, for what a list of texts cannot say, such as which messages are in it and which are not.
    /// An error ends it at once.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="problem">What is wrong with an answer, or null when it is right.</param>
    /// <param name="tries">How long to go on asking: as long as this many tries three seconds apart. With one, a tool that only reads still gets a moment, and any other is called once.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>Whether the answer was right.</returns>
    public async Task<bool> JudgeAsync(string tool, string step, Func<string, string?> problem, int tries, params (string Name, object? Value)[] arguments)
    {
        var (isError, text, wrong) = await JudgedAsync(tool, problem, tries, arguments);
        if (isError)
        {
            Record(tool, step, Judge(text), text);
            return false;
        }

        if (wrong is not null)
        {
            Record(tool, step, Outcome.Failed, wrong);
            return false;
        }

        RecordAnswer(tool, step, text);
        return true;
    }

    /// <summary>
    /// As <see cref="JudgeAsync"/>, for an answer the run can still do something about when it stays wrong: that gets no line in the
    /// report, and neither does a right one. An error does.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="problem">What is wrong with an answer, or null when it is right.</param>
    /// <param name="tries">How long to go on asking, as for <see cref="JudgeAsync"/>.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>What was still wrong at the end, or null when the answer was right or an error.</returns>
    public async Task<string?> SettlesAsync(string tool, string step, Func<string, string?> problem, int tries, params (string Name, object? Value)[] arguments)
    {
        var (isError, text, wrong) = await JudgedAsync(tool, problem, tries, arguments);
        if (isError)
        {
            Record(tool, step, Judge(text), text);
        }

        return wrong;
    }

    /// <summary>Calls a tool until its answer is right, an error comes or the time is over.</summary>
    /// <returns>Whether it ended with an error, the last answer, and what is wrong with it.</returns>
    private async Task<(bool IsError, string Text, string? Wrong)> JudgedAsync(string tool, Func<string, string?> problem, int tries, (string Name, object? Value)[] arguments)
    {
        arguments = await WithServerAsync(tool, arguments);
        var patience = PatienceFor(tool, tries, arguments, _beforeAnotherTry);
        while (true)
        {
            var (isError, text) = await RawAsync(_live, tool, arguments);
            var wrong = isError ? null : problem(text);
            if (isError || wrong is null || !await patience.WaitAsync())
            {
                return (isError, text, wrong);
            }
        }
    }

    /// <summary>A run through another server process, which counts as part of this one. Its lines are its own.</summary>
    /// <param name="client">A client of that server, which stays the caller's to dispose of.</param>
    /// <returns>The run, which is not to be disposed of.</returns>
    internal LiveRun Through(McpClient client) => new(client, _preview, _dataDirectory, _beforeAnotherTry) { _guildId = _guildId, _bot = _bot, Coverage = Coverage, Times = Times, Gateway = Gateway, Turns = Turns };

    /// <summary>
    /// Makes some calls to a server process that has just started, which remembers nothing of what Discord said before. Their lines go
    /// in this run's report.
    /// </summary>
    /// <param name="steps">Makes the calls on the run it is given.</param>
    public async Task WithNewServerAsync(Func<LiveRun, Task> steps)
    {
        await using var client = await ConnectAsync("chordly-new", EnvironmentFor(_guildId, _dataDirectory, preview: false, Bot));
        var run = Through(client);
        try
        {
            await steps(run);
        }
        finally
        {
            Steps.AddRange(run.Steps);
        }
    }
}
