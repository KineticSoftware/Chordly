using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Chordly.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Live;

/// <summary>What happened to one call of a live run.</summary>
internal enum Outcome
{
    Passed,
    Previewed,
    NoPermission,
    Refused,
    Failed,
    Skipped,

    /// <summary>Discord said no to something the run asked for so that it would.</summary>
    Expected,
}

/// <summary>One line of the report.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="Step">What was tried.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="Note">The start of the answer when it was not a success, or why the tool was left out.</param>
internal sealed record LiveStep(string Tool, string Step, Outcome Outcome, string Note);

/// <summary>
/// Calls the tools of real server processes and keeps what happened. One process changes things and one runs in preview mode, for
/// the tools that must not be let loose on a real server. Both are confined to one server by the server's own allow-list.
/// </summary>
internal sealed partial class LiveRun : IAsyncDisposable
{
    private readonly McpClient _live;
    private readonly McpClient _preview;
    private readonly string _dataDirectory;

    private LiveRun(McpClient live, McpClient preview, string dataDirectory, TimeSpan beforeAnotherTry)
    {
        _live = live;
        _preview = preview;
        _dataDirectory = dataDirectory;
        _beforeAnotherTry = beforeAnotherTry;
    }

    public List<LiveStep> Steps { get; } = [];

    /// <summary>Where the time goes. A run that is part of another one counts in the same place.</summary>
    public LiveTimes Times { get; private init; } = new(TimeProvider.System);

    /// <summary>Why the steps that edit roles are left out of this run, or null when they are not.</summary>
    public string? NoRoleEdits { get; private set; }

    /// <summary>Which parameters the calls that worked have used.</summary>
    public LiveCoverage Coverage { get; private init; } = new();

    /// <summary>The servers' own log lines for calls that ended in an unexpected error.</summary>
    private static readonly ConcurrentQueue<string> s_failures = new();

    /// <summary>Starts both server processes against one server. They, and all that the run starts and asks later, use the one bot.</summary>
    /// <param name="guildId">The only server they may act in.</param>
    /// <param name="bot">The test bot of this run.</param>
    /// <returns>The run.</returns>
    public static async Task<LiveRun> StartAsync(string guildId, LiveTestBot bot)
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), "chordly-live-" + Guid.NewGuid().ToString("N"));
        var live = await ConnectAsync("chordly-live", EnvironmentFor(guildId, dataDirectory, preview: false, bot));
        var preview = await ConnectAsync("chordly-preview", EnvironmentFor(guildId, dataDirectory, preview: true, bot));
        return new LiveRun(live, preview, dataDirectory, TimeSpan.FromSeconds(3)) { _guildId = guildId, _bot = bot };
    }

    /// <summary>The test bot of this run. What the run does past the tools must use it too.</summary>
    /// <exception cref="InvalidOperationException">This is a rehearsal, which has none.</exception>
    public LiveTestBot Bot => _bot ?? throw new InvalidOperationException("A rehearsal has no test bot.");

    private LiveTestBot? _bot;

    private string _guildId = string.Empty;
    private HashSet<string>? _takeServer;

    /// <summary>
    /// The bot's answer about the servers it is in, from a process of its own with no server allow-list, which would leave the other
    /// servers out. It is read-only, so nothing can be changed outside the test server with it.
    /// </summary>
    /// <returns>The text of get_bot_identity with the servers included.</returns>
    public async Task<string> EveryServerAsync()
    {
        await using var client = await ConnectAsync("chordly-servers", EnvironmentForServerList(_guildId, _dataDirectory, Bot));
        return (await RawAsync(client, "get_bot_identity", [("include", "servers")])).Text;
    }

    public async Task<IReadOnlyList<string>> ToolNamesAsync()
        => [.. (await _live.ListToolsAsync(cancellationToken: LiveStop.Token)).Select(tool => tool.Name)];

    /// <summary>Calls a tool that is expected to work, and returns its answer, or null when it did not.</summary>
    public async Task<string?> CallAsync(string tool, string step, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await RawAsync(_live, tool, arguments);
        if (!isError)
        {
            RecordAnswer(tool, step, text);
            return text;
        }

        Record(tool, step, PermissionError().IsMatch(text) ? Outcome.NoPermission : Outcome.Failed, text);
        return null;
    }

    /// <summary>
    /// Calls a tool that is expected to work and whose answer must hold some texts, such as what an earlier call sent. An answer that
    /// lacks one is a failure, though the call itself succeeded.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task ExpectAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await SettledAsync(tool, (isError, answer) => isError || Missing(answer, expected) is null, arguments);
        RecordExpected(tool, step, isError, text, expected);
    }

    /// <summary>Keeps the line for a call that is expected to work and whose answer must hold some texts.</summary>
    private void RecordExpected(string tool, string step, bool isError, string text, string[] expected)
    {
        if (isError)
        {
            Record(tool, step, PermissionError().IsMatch(text) ? Outcome.NoPermission : Outcome.Failed, text);
        }
        else if (Missing(text, expected) is { } missing)
        {
            Record(tool, step, Outcome.Failed, $"The answer does not hold \"{missing}\": {text}");
        }
        else
        {
            RecordAnswer(tool, step, text);
        }
    }

    /// <summary>What the report says when Discord takes no more new pictures from the bot for now.</summary>
    internal const string TooFast = "Discord says the bot changes its pictures too fast, and does not say for how long";

    /// <summary>Whether Discord refused a new avatar or banner because there were too many lately. That is no rate limit with headers but an error about the field.</summary>
    /// <param name="answer">What a tool or the start of a process said.</param>
    /// <returns>True when it did.</returns>
    internal static bool IsTooFast(string answer)
        => answer.Contains("Discord error 50035", StringComparison.Ordinal) && answer.Contains("too fast", StringComparison.OrdinalIgnoreCase);

    /// <summary>As <see cref="ExpectAsync"/>, for a call that sends new pictures of the bot. When there were too many lately, the report says that it was left out.</summary>
    /// <param name="tool">The tool, one that changes something.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>False when it was left out.</returns>
    public async Task<bool> ExpectUnlessTooFastAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await RawAsync(_live, tool, arguments);
        if (isError && IsTooFast(text))
        {
            Skip(tool, $"{step}: {TooFast}");
            return false;
        }

        RecordExpected(tool, step, isError, text, expected);
        return true;
    }

    /// <summary>Keeps a line for something that was checked another way, such as by asking Discord directly what a tool left.</summary>
    /// <param name="tool">The tool that is checked.</param>
    /// <param name="step">What was checked.</param>
    /// <param name="holds">Whether it is as it should be.</param>
    /// <param name="otherwise">What the report says when it is not. It is public, so no member's name belongs in it.</param>
    public void Check(string tool, string step, bool holds, string otherwise)
        => Record(tool, step, holds ? Outcome.Passed : Outcome.Failed, holds ? string.Empty : otherwise);

    /// <summary>As <see cref="ExpectAsync"/>, for an answer that must no longer hold some texts, such as what was just removed.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="unwanted">The texts the answer must not hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task LacksAsync(string tool, string step, string[] unwanted, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await SettledAsync(tool, (isError, answer) => isError || !Array.Exists(unwanted, part => answer.Contains(part, StringComparison.Ordinal)), arguments);
        if (isError)
        {
            Record(tool, step, Judge(text), text);
        }
        else if (Array.Find(unwanted, part => text.Contains(part, StringComparison.Ordinal)) is { } found)
        {
            Record(tool, step, Outcome.Failed, $"The answer still holds \"{found}\".");
        }
        else
        {
            RecordAnswer(tool, step, text);
        }
    }

    /// <summary>
    /// As <see cref="ExpectAsync"/>, for what Discord shows only after a while, such as a new message in its search index: it asks
    /// again for up to a minute.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="expected">The texts the answer must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task ExpectSoonAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
    {
        arguments = await WithServerAsync(tool, arguments);
        var patience = PatienceFor(tool, tries: 21, arguments, _beforeAnotherTry);
        do
        {
            var (isError, text) = await RawAsync(_live, tool, arguments);
            if (!isError && Missing(text, expected) is null)
            {
                RecordAnswer(tool, step, text);
                return;
            }
        }
        while (await patience.WaitAsync());

        await ExpectAsync(tool, step, expected, arguments); // the line that says what is missing
    }

    /// <summary>
    /// Whether a line of the report fails the run. A refusal does, so that a lost permission or a changed rule is noticed; the
    /// few that are how the test server is are named here.
    /// </summary>
    /// <param name="step">The line.</param>
    /// <returns>True when the run must fail.</returns>
    internal static bool Fails(LiveStep step)
        => step.Outcome == Outcome.Failed
            || (step.Outcome is Outcome.Refused or Outcome.NoPermission && !s_allowed.Contains((step.Tool, step.Step)));

    /// <summary>What Discord refuses because of what the test server is: a vanity URL needs a server boosted to level 3.</summary>
    private static readonly HashSet<(string Tool, string Step)> s_allowed = [("get_server", "vanity_url")];

    /// <summary>
    /// Calls a tool that Discord is meant to refuse because of something the run has done. The answer must be an error that holds
    /// the texts.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="why">Why the refusal is meant to happen, for the report.</param>
    /// <param name="expected">The texts the error must hold.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task RefusalAsync(string tool, string step, string why, string[] expected, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await SettledAsync(tool, (isError, answer) => JudgeRefusal(isError, answer, why, expected).Outcome == Outcome.Expected, arguments);
        var (outcome, note) = JudgeRefusal(isError, text, why, expected);
        Record(tool, step, outcome, note);
    }

    /// <summary>What the answer means to a call that is meant to be refused, and what the report says of it.</summary>
    /// <param name="isError">Whether the call ended in an error.</param>
    /// <param name="text">The text of the answer.</param>
    /// <param name="why">Why the refusal is meant to happen.</param>
    /// <param name="expected">The texts the error must hold.</param>
    /// <returns>The outcome and the note.</returns>
    /// <remarks>An answer that got through is left out of the note: it can name the server's members, and the report is public.</remarks>
    internal static (Outcome Outcome, string Note) JudgeRefusal(bool isError, string text, string why, string[] expected)
        => !isError ? (Outcome.Failed, "Discord did not refuse this.")
            : Missing(text, expected) is { } missing ? (Outcome.Failed, $"The refusal does not hold \"{missing}\": {text}")
            : (Outcome.Expected, "This is meant to happen: " + why);

    /// <summary>
    /// A note as the report holds it: without webhook URLs or the test server's ID, on one line of its table, and cut short.
    /// </summary>
    /// <param name="note">What Discord or the run said.</param>
    /// <param name="guildId">The test server's ID, which GitHub Actions keeps secret; empty when the run has none.</param>
    /// <returns>The note to show.</returns>
    internal static string Shown(string note, string guildId)
    {
        // The ID is taken out before the note is cut: part of an ID would get past what hides the whole of it.
        var shown = WebhookUrl().Replace(note, "(webhook URL)");
        if (guildId.Length > 0)
        {
            shown = shown.Replace(guildId, "(test server)", StringComparison.Ordinal);
        }

        shown = shown.ReplaceLineEndings(" ").Replace('|', '/');
        return shown.Length > 220 ? shown[..220] : shown;
    }

    /// <summary>The first of some texts that an answer does not hold, or null.</summary>
    /// <param name="answer">The text of an answer.</param>
    /// <param name="expected">The texts it must hold.</param>
    /// <returns>The first one missing, or null.</returns>
    internal static string? Missing(string answer, string[] expected)
        => Array.Find(expected, text => !answer.Contains(text, StringComparison.Ordinal));

    /// <summary>Calls a tool that the server may refuse for a reason that is not a fault, such as a feature the server lacks.</summary>
    public async Task<string?> TryAsync(string tool, string step, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await RawAsync(_live, tool, arguments);
        if (isError)
        {
            Record(tool, step, Judge(text), text);
            return null;
        }

        RecordAnswer(tool, step, text);
        return text;
    }

    /// <summary>
    /// The line of a successful answer that says Discord would not give one part of it, or null. Some tools report a refusal there
    /// instead of failing the whole call.
    /// </summary>
    /// <param name="answer">The text of a successful answer.</param>
    /// <returns>The first such line, or null.</returns>
    internal static string? RefusedPart(string answer)
        => PartRefused().Match(answer) is { Success: true } part ? part.Value : null;

    /// <summary>Keeps the line for a call that did not fail, which may still have had one part refused.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="answer">The text of the answer.</param>
    private void RecordAnswer(string tool, string step, string answer)
    {
        var part = RefusedPart(answer);
        Record(tool, step, part is null ? Outcome.Passed : Judge(part), part ?? string.Empty);
    }

    /// <summary>Calls a tool in preview mode: its checks and reads run against Discord and the change is not sent.</summary>
    public async Task PreviewAsync(string tool, string step, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await RawAsync(_preview, tool, arguments);
        var (outcome, note) = JudgePreview(isError, text, unknown: null);
        Record(tool, step, outcome, note);
    }

    /// <summary>
    /// As <see cref="PreviewAsync"/>, for a call about a made-up ID that the tool looks up first: Discord not finding it is the
    /// right answer, and the report says so.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="unknown">What Discord calls the thing it cannot find.</param>
    /// <param name="arguments">The tool's arguments.</param>
    public async Task PreviewUnknownAsync(string tool, string step, string unknown, params (string Name, object? Value)[] arguments)
    {
        var (isError, text) = await RawAsync(_preview, tool, arguments);
        var (outcome, note) = JudgePreview(isError, text, unknown);
        Record(tool, step, outcome, note);
    }

    /// <summary>What the answer to a call in preview mode means, and what the report says of it.</summary>
    /// <param name="isError">Whether the call ended in an error.</param>
    /// <param name="text">The text of the answer.</param>
    /// <param name="unknown">What Discord is expected not to find, or null when it should find everything.</param>
    /// <returns>The outcome and the note.</returns>
    internal static (Outcome Outcome, string Note) JudgePreview(bool isError, string text, string? unknown)
    {
        if (!isError)
        {
            // Every call made this way would change something, so an answer that is not an error means it was not held back.
            return (Outcome.Failed, "Preview mode did not stop this: " + text);
        }

        if (text.Contains("Preview mode (CHORDLY_PREVIEW): nothing was changed", StringComparison.Ordinal))
        {
            return (Outcome.Previewed, string.Empty);
        }

        return unknown is not null && text.Contains(unknown, StringComparison.Ordinal)
            ? (Outcome.Expected, $"This is meant to happen: the test sends a made-up ID, and Discord answered \"{unknown}\".")
            : (Judge(text), text);
    }

    /// <summary>
    /// What an error means. The protocol shows nothing but the tool's name for an error the server did not expect, so that is a
    /// fault; an error the server explains is Discord or Chordly saying no.
    /// </summary>
    private static Outcome Judge(string text)
        => PermissionError().IsMatch(text) ? Outcome.NoPermission : Unexplained(text) ? Outcome.Failed : Outcome.Refused;

    private static bool Unexplained(string text)
        => text.StartsWith("An error occurred invoking", StringComparison.Ordinal) && text.EndsWith("'.", StringComparison.Ordinal);

    /// <summary>Removes something the run made. A failure is reported, so nothing is left behind unnoticed.</summary>
    public Task RemoveAsync(string tool, string step, params (string Name, object? Value)[] arguments) => CallAsync(tool, step, arguments);

    /// <summary>Calls a tool without keeping a line in the report, for tidying up.</summary>
    public async Task<string> QuietAsync(string tool, params (string Name, object? Value)[] arguments) => (await RawAsync(_live, tool, arguments)).Text;

    public void Skip(string tool, string why) => Record(tool, "not run", Outcome.Skipped, why);

    /// <summary>Leaves every step that edits a role out of this run. The run is not told off for what only those steps use.</summary>
    /// <param name="why">Why, for the report.</param>
    public void LeaveOutRoleEdits(string why)
    {
        NoRoleEdits = why;
        Coverage.LeaveOut("save_role.roleId");
    }

    /// <summary>Whether some steps are left out because they edit roles, which the report then says.</summary>
    /// <param name="tool">The tool the steps are about.</param>
    /// <param name="what">What the steps check.</param>
    /// <returns>True when they must not be done.</returns>
    public bool SkipsRoleEdit(string tool, string what)
    {
        if (NoRoleEdits is not { } why)
        {
            return false;
        }

        Skip(tool, $"{what}: {why}");
        return true;
    }

    /// <summary>Keeps a line for something the run does without a tool, which did not work.</summary>
    /// <param name="tool">The tool that is left unchecked.</param>
    /// <param name="step">What was tried.</param>
    /// <param name="why">What went wrong.</param>
    public void Fail(string tool, string step, string why) => Record(tool, step, Outcome.Failed, why);

    /// <summary>
    /// Keeps a failed line for every tool parameter that no call has used and that is not named in <see cref="LiveCoverage.Exceptions"/>,
    /// so that a new parameter is not left out of the live run unnoticed. For the end of a run.
    /// </summary>
    public async Task CheckParametersAsync()
    {
        var tools = await _live.ListToolsAsync(cancellationToken: LiveStop.Token);
        foreach (var (path, problem) in Coverage.Problems(tools.Select(tool => (tool.Name, tool.JsonSchema)), LiveCoverage.Exceptions))
        {
            Fail(path.Split('.')[0], "parameters: " + path, problem);
        }
    }

    /// <summary>
    /// Where a line stands in the report: what fails the run first, then what somebody could look at, and what went as it should last.
    /// </summary>
    /// <param name="step">The line.</param>
    /// <returns>Its place; lines with the same one stay in the order of the run.</returns>
    internal static int Place(LiveStep step) => step.Outcome switch
    {
        Outcome.Failed => 0,
        Outcome.Refused when Fails(step) => 1,
        Outcome.NoPermission when Fails(step) => 2,
        Outcome.Refused or Outcome.NoPermission => 3,
        Outcome.Skipped => 4,
        Outcome.Previewed => 5,
        Outcome.Expected => 6,
        _ => 7,
    };

    /// <summary>The report as a table, sorted by <see cref="Place"/>. The workflow keeps this order wherever it shows lines of it.</summary>
    /// <returns>The table.</returns>
    public string Report()
    {
        var report = new StringBuilder("| Tool | Step | Outcome | Note |\n|---|---|---|---|\n");
        foreach (var step in Steps.OrderBy(Place))
        {
            report.Append("| ").Append(step.Tool).Append(" | ").Append(step.Step).Append(" | ").Append(step.Outcome).Append(" | ").Append(step.Note).Append(" |\n");
        }

        return report.ToString();
    }

    public async ValueTask DisposeAsync()
    {
        await _live.DisposeAsync();
        await _preview.DisposeAsync();
        Gateway.Dispose();
        Turns.Dispose();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    internal static async Task<McpClient> ConnectAsync(
        string name, Dictionary<string, string?> environment, Action<string>? written = null, McpClientOptions? options = null, params string[] arguments)
    {
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = name,
            Command = "dotnet",
            Arguments = [typeof(ServiceCollectionExtensions).Assembly.Location, .. arguments],
            EnvironmentVariables = environment,
            StandardErrorLines = line =>
            {
                written?.Invoke(line);
                if (line.Contains(" FAILED ", StringComparison.Ordinal))
                {
                    s_failures.Enqueue(line);
                }
            },
        });
        return await McpClient.CreateAsync(transport, options, cancellationToken: LiveStop.Token);
    }
    /// <summary>What a server process is started with, over what it takes from the developer's environment.</summary>
    /// <param name="guildId">The only server it may act in.</param>
    /// <param name="dataDirectory">Where it keeps its own data.</param>
    /// <param name="preview">Whether it runs in preview mode.</param>
    /// <param name="bot">The test bot it runs as, or null to leave the token to the caller.</param>
    /// <returns>The variables; one with no value is taken away from the process.</returns>
    internal static Dictionary<string, string?> EnvironmentFor(string guildId, string dataDirectory, bool preview, LiveTestBot? bot)
    {
        var environment = new Dictionary<string, string?>
        {
            ["CHORDLY_DISCORD_GUILD_ID"] = guildId,
            ["CHORDLY_ALLOWED_GUILD_IDS"] = guildId,
            ["CHORDLY_DIRECT_MESSAGES"] = "false",
            ["CHORDLY_DATA_DIR"] = dataDirectory,
            ["CHORDLY_PREVIEW"] = preview ? "true" : "false",
            ["CHORDLY_READONLY"] = "false",
            ["CHORDLY_TOOL_GROUPS"] = null,
            // A developer's own settings must not leak in and change the bot or how the server is reached.
            ["CHORDLY_TRANSPORT"] = null,
            ["CHORDLY_BOT_APPLY_IDENTITY"] = "false",
            ["CHORDLY_PERSONA_ENABLED"] = "false",
            ["CHORDLY_PRESENCE_ENABLED"] = "false",
            ["CHORDLY_COMMANDS_ENABLED"] = "false",
            ["CHORDLY_CONFIRM_DESTRUCTIVE"] = "false",
        };

        // Only what acts as the member bot gets its token, and as its own.
        environment[LiveAccounts.MemberVariable] = null;
        LiveTestBot.TakeOthers(environment);
        bot?.Give(environment);
        return environment;
    }

    /// <summary>What the process that lists the bot's servers is started with: as the others, without the allow-list and read-only.</summary>
    /// <param name="guildId">The test server.</param>
    /// <param name="dataDirectory">Where it keeps its own data.</param>
    /// <param name="bot">The test bot it runs as, or null to leave the token to the caller.</param>
    /// <returns>The variables; one with no value is taken away from the process.</returns>
    internal static Dictionary<string, string?> EnvironmentForServerList(string guildId, string dataDirectory, LiveTestBot? bot)
    {
        var environment = EnvironmentFor(guildId, dataDirectory, preview: false, bot);
        environment["CHORDLY_ALLOWED_GUILD_IDS"] = null;
        environment["Discord__AllowedGuildIds"] = null; // the same setting in the host's own form
        environment["CHORDLY_READONLY"] = "true";
        return environment;
    }

    /// <summary>
    /// Calls a tool, and if it only reads, asks again for a moment while the answer is not right: Discord can be a little behind the
    /// change that was just made. A tool that changes something is called once.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="right">Whether an answer is as it should be, or one that asking again would not help. It is told whether the call ended in an error.</param>
    /// <param name="arguments">The tool's arguments.</param>
    /// <returns>The last answer.</returns>
    private async Task<(bool IsError, string Text)> SettledAsync(string tool, Func<bool, string, bool> right, (string Name, object? Value)[] arguments)
    {
        arguments = await WithServerAsync(tool, arguments); // once, so that every try is the same call
        var patience = PatienceFor(tool, tries: 1, arguments, _beforeAnotherTry);
        while (true)
        {
            var answer = await RawAsync(_live, tool, arguments);
            if (right(answer.IsError, answer.Text) || !await patience.WaitAsync())
            {
                return answer;
            }
        }
    }

    /// <summary>How long to go on asking for an answer that is not right yet.</summary>
    /// <param name="tool">The tool. One that only reads is given a moment even when a single try was asked for.</param>
    /// <param name="tries">How many tries with the usual wait in between it is to last for.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="usual">The usual wait.</param>
    /// <returns>The waits. Between searches they are longer from the start, as every try is one that a later search has to wait for.</returns>
    internal static LivePatience PatienceFor(string tool, int tries, (string Name, object? Value)[] arguments, TimeSpan usual)
    {
        var waits = Reads(tool) ? Math.Max(tries - 1, 2) : tries - 1;
        return LiveTurns.LimitOf(tool, arguments) == "search" ? new(waits, usual, 2 * usual) : new(waits, usual);
    }

    /// <summary>Whether a tool only reads, so that calling it again changes nothing. Chordly names its reading tools for it.</summary>
    /// <param name="tool">The tool.</param>
    /// <returns>True for a reading tool.</returns>
    internal static bool Reads(string tool)
        => tool.StartsWith("get_", StringComparison.Ordinal) || tool.StartsWith("list_", StringComparison.Ordinal)
            || tool.StartsWith("read_", StringComparison.Ordinal) || tool.StartsWith("search_", StringComparison.Ordinal);

    private async Task<(bool IsError, string Text)> RawAsync(McpClient client, string tool, (string Name, object? Value)[] arguments)
    {
        arguments = await WithServerAsync(tool, arguments);
        var sameProcess = client == _live || client == _preview; // a process of its own keeps its own count, and none of the calls to one needs a turn
        return await Turns.TakeAsync(sameProcess ? LiveTurns.LimitOf(tool, arguments) : null, () => SendAsync(client, tool, arguments));
    }

    private async Task<(bool IsError, string Text)> SendAsync(McpClient client, string tool, (string Name, object? Value)[] arguments)
    {
        // No pause between calls: the server itself waits when Discord's rate limits ask for it.
        var from = Stopwatch.GetTimestamp();
        var result = await client.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value), cancellationToken: LiveStop.Token);
        Times.Called(Stopwatch.GetElapsedTime(from));
        // A previewed call changes nothing, so it shows nothing about its parameters. A rehearsal has one server for both.
        if (result.IsError != true && (client != _preview || _preview == _live))
        {
            Coverage.Used(tool, arguments);
        }

        return (result.IsError == true, string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
    }

    /// <summary>
    /// Adds the server's ID to a call until one that named it has worked for the tool. Every tool that takes one is so tried both
    /// with it and, from then on, with the default server.
    /// </summary>
    /// <param name="tool">The tool.</param>
    /// <param name="arguments">The arguments it is to be called with.</param>
    /// <returns>The arguments to call it with.</returns>
    internal async Task<(string Name, object? Value)[]> WithServerAsync(string tool, (string Name, object? Value)[] arguments)
    {
        const string Server = "guildId";
        _takeServer ??= [.. (await _live.ListToolsAsync(cancellationToken: LiveStop.Token))
            .Where(each => LiveCoverage.Parameters(each.Name, each.JsonSchema).Contains($"{each.Name}.{Server}"))
            .Select(each => each.Name)];
        return !_takeServer.Contains(tool) || Coverage.IsUsed($"{tool}.{Server}") || arguments.Any(argument => argument.Name == Server)
            ? arguments
            : [.. arguments, (Server, _guildId)];
    }

    private void Record(string tool, string step, Outcome outcome, string note)
    {
        // The protocol hides what an unexpected error was; the server's log says.
        if (Unexplained(note)
            && s_failures.LastOrDefault(line => line.Contains(tool + " ", StringComparison.Ordinal)) is { } logged)
        {
            note = logged[logged.IndexOf(" FAILED ", StringComparison.Ordinal)..];
        }

        Steps.Add(new LiveStep(tool, step, outcome, Shown(LiveAccounts.Current.Hide(note), _guildId)));
        Times.Step(tool, step);
    }

    [GeneratedRegex(@"Discord error 500(?:01|13)\b|Missing Permissions|Missing Access")]
    private static partial Regex PermissionError();

    /// <summary>A refused section or list. A sound that needs more boosts also reads "not available", but not after a colon.</summary>
    [GeneratedRegex(@"^.*: not available(?:\. | \().*$", RegexOptions.Multiline)]
    private static partial Regex PartRefused();

    [GeneratedRegex(@"https://\S*/api/webhooks/\S+")]
    private static partial Regex WebhookUrl();
}
