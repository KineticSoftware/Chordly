using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>What the steps about the server's own settings, roles, rules and webhooks need besides the common checks.</summary>
internal sealed partial class LiveRun
{
    /// <summary>The pause before each call. Discord's rate limits are tight on some routes; a rehearsal against a fake needs none.</summary>
    private readonly TimeSpan _betweenCalls = TimeSpan.FromMilliseconds(400);

    /// <summary>The usual wait before a read is tried again (see <see cref="LivePatience"/>).</summary>
    private readonly TimeSpan _beforeAnotherTry = TimeSpan.FromSeconds(3);

    private LiveRun(McpClient live, McpClient preview, string guildId, TimeSpan pause)
        : this(live, preview, dataDirectory: string.Empty)
    {
        _guildId = guildId;
        _betweenCalls = _beforeAnotherTry = pause;
    }

    /// <summary>A run against servers that are already there and do not reach Discord, to try the steps themselves.</summary>
    /// <param name="live">A client of the server that changes things.</param>
    /// <param name="preview">A client of the one in preview mode.</param>
    /// <param name="guildId">ID of the made-up server.</param>
    /// <returns>The run. The clients stay the caller's to dispose of.</returns>
    internal static LiveRun Rehearse(McpClient live, McpClient preview, string guildId) => new(live, preview, guildId, TimeSpan.Zero);

    /// <summary>
    /// Calls a tool whose answer must hold some texts, and returns the answer. Unlike <see cref="ExpectAsync"/>, a miss names only
    /// the missing text: the answers read here can hold the names of members, and the report is public.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold. They must be fit for a public report.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>The answer, or null when the call failed.</returns>
    public Task<string?> ShowsAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
        => ShowsAsync(tool, step, [.. expected.Select(text => ("\"" + text + "\"", text))], tries: 1, arguments);

    /// <summary>As the other <c>ShowsAsync</c>, asking again for up to half a minute, for what Discord shows only after a moment.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold. They must be fit for a public report.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>The answer, or null when the call failed.</returns>
    public Task<string?> ShowsSoonAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
        => ShowsAsync(tool, step, [.. expected.Select(text => ("\"" + text + "\"", text))], tries: 10, arguments);

    /// <summary>As the other <c>ShowsAsync</c>, for texts that must not be in a public report: a miss is reported by what the text is.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">What each text is, and the text.</param>
    /// <param name="tries">How long to go on asking: as long as this many tries with the usual wait in between. With one, it asks once.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>The answer, or null when the call failed.</returns>
    public async Task<string?> ShowsAsync(string tool, string step, (string What, string Text)[] expected, int tries, params (string Name, object? Value)[] arguments)
    {
        LivePatience patience = new(tries - 1, _beforeAnotherTry);
        while (true)
        {
            var (isError, text) = await RawAsync(_live, tool, arguments);
            var missing = isError ? null : NotShown(text, expected);
            var refused = isError || RefusedPart(text) is not null;
            if ((refused || missing is not null) && await patience.WaitAsync())
            {
                continue;
            }

            if (isError)
            {
                Record(tool, step, Judge(text), text);
                return null;
            }

            if (missing is not null && !refused)
            {
                Record(tool, step, Outcome.Failed, $"The answer does not show {missing}.");
            }
            else
            {
                RecordAnswer(tool, step, text);
            }

            return text;
        }
    }

    /// <summary>What the first of some texts is that an answer does not hold, or null.</summary>
    /// <param name="answer">The text of an answer.</param>
    /// <param name="expected">What each text is, and the text.</param>
    /// <returns>What is missing, or null.</returns>
    internal static string? NotShown(string answer, (string What, string Text)[] expected)
    {
        foreach (var (what, text) in expected)
        {
            if (!answer.Contains(text, StringComparison.Ordinal))
            {
                return what;
            }
        }

        return null;
    }

    /// <summary>Asks Discord itself for something, and keeps a failed line when it will not say, so that the run goes on.</summary>
    /// <param name="tool">The tool that is checked with it.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="read">The request.</param>
    /// <returns>Discord's answer, or null when there is none.</returns>
    public async Task<JsonNode?> AskDiscordAsync(string tool, string step, Func<Task<JsonNode?>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception e) when (e is JsonException || LiveStop.IsFailedRequest(e))
        {
            Fail(tool, step, "Discord did not answer the check: " + e.Message);
            return null;
        }
    }

    /// <summary>Checks what a tool left behind by asking Discord itself, for what no tool shows.</summary>
    /// <param name="tool">The tool that is checked.</param>
    /// <param name="step">What was checked.</param>
    /// <param name="read">The request.</param>
    /// <param name="fields">Fields by path (see <see cref="LiveJson.At"/>) with the text each must have, or null for none.</param>
    /// <returns>Discord's answer, or null when there is none.</returns>
    public async Task<JsonNode?> LeftBehindAsync(string tool, string step, Func<Task<JsonNode?>> read, params (string Path, string? Value)[] fields)
    {
        var answer = await AskDiscordAsync(tool, step, read);
        if (answer is not null)
        {
            var wrong = LiveJson.Differs(answer, fields);
            Check(tool, step, wrong is null, wrong ?? string.Empty);
        }

        return answer;
    }
}
