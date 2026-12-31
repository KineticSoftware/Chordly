using System.Text.RegularExpressions;
using Chordly.Tests.Live;
using Chordly.Tests.Support;

namespace Chordly.Tests.Repository;

/// <summary>
/// The restore's variables are wired through three workflows by hand, and one left out would read as not set, so that its setting
/// is silently left alone. These tests hold the workflows and the document to the list the code reads (R-123).
/// </summary>
public partial class LiveRestoreWorkflowTests
{
    private static readonly string s_called = Text(".github", "workflows", "restore-live-server.yml");

    private static readonly string[] s_callers = [Text(".github", "workflows", "live.yml"), Text(".github", "workflows", "live-restore.yml")];

    private static readonly IReadOnlyList<string> s_variables = LiveRestoreValues.Read(_ => null).Variables;

    /// <summary>Each variable reaches the restore, under its own name.</summary>
    [Fact]
    public void Every_variable_is_in_the_restores_environment()
        => Assert.All(s_variables.Select(variable => LiveRestoreValues.Prefix + variable), name => Assert.True(
            s_called.Contains($"          {name}: ${{{{ secrets.{name} }}}}\n", StringComparison.Ordinal)
                || s_called.Contains($"          {name}: ${{{{ vars.{name} }}}}\n", StringComparison.Ordinal),
            $"restore-live-server.yml does not set {name}."));

    /// <summary>Both callers pass every secret the restore declares: a variable from the variables, so that it is hidden in logs.</summary>
    [Fact]
    public void Every_declared_secret_is_passed_by_both_callers()
    {
        var declared = DeclaredSecret().Matches(s_called).Select(match => match.Groups[1].Value).ToList();

        Assert.Contains("DISCORD_TEST_GUILD_ID", declared);
        Assert.All(s_callers, caller => Assert.All(declared, name => Assert.Contains(
            $"      {name}: ${{{{ {(name.StartsWith(LiveRestoreValues.Prefix, StringComparison.Ordinal) ? "vars" : "secrets")}.{name} }}}}",
            caller,
            StringComparison.Ordinal)));
    }

    /// <summary>The numbers of the test bots.</summary>
    public static TheoryData<int> Bots() => new(Enumerable.Range(1, LiveBotPool.Size));

    /// <summary>Every test bot reaches the restore, the test and the step that puts the intents back, as each may be the one that ran.</summary>
    /// <param name="number">The bot's number.</param>
    [Theory]
    [MemberData(nameof(Bots))]
    public void Every_test_bot_is_passed_on(int number)
    {
        var secret = LiveTestBot.Secret(number);
        var value = $": ${{{{ secrets.{secret} }}}}\n";

        Assert.Contains(secret, DeclaredSecret().Matches(s_called).Select(match => match.Groups[1].Value));
        Assert.All((string[])[s_called, s_callers[0]], workflow => Assert.Contains($"          {LiveTestBot.Variable(number)}{value}", workflow, StringComparison.Ordinal));
        Assert.Contains($"          TOKEN_{number}{value}", IntentsStep(), StringComparison.Ordinal);
    }

    /// <summary>The step that puts the intents back goes through all of the test bots, and not only the first.</summary>
    [Fact]
    public void The_intents_are_put_back_for_every_bot()
        => Assert.Contains($"\n          for number in {string.Join(' ', Enumerable.Range(1, LiveBotPool.Size))}; do\n", IntentsStep(), StringComparison.Ordinal);

    /// <summary>The live test says which bot to start at, and an attempt more is the next bot.</summary>
    [Fact]
    public void The_run_says_which_bot_to_start_at()
        => Assert.Contains($"export {LiveBotPool.StartVariable}=$(( GITHUB_RUN_NUMBER + GITHUB_RUN_ATTEMPT ))\n", s_callers[0], StringComparison.Ordinal);

    /// <summary>Secrets are passed one by one, so that the called workflow gets no other.</summary>
    [Fact]
    public void No_workflow_passes_every_secret()
        => Assert.All(s_callers, caller => Assert.DoesNotContain("secrets: inherit", caller, StringComparison.Ordinal));

    /// <summary>What can name the server, or is free text, is never read in the open.</summary>
    [Fact]
    public void Names_and_free_text_are_passed_as_secrets()
        => Assert.All(
            (string[])
            [
                "NAME", "DESCRIPTION", "ICON", "SYSTEM_CHANNEL", "RULES_CHANNEL",
                "UPDATES_CHANNEL", "AFK_CHANNEL", "SAFETY_ALERTS_CHANNEL", "WIDGET_CHANNEL", "WELCOME_DESCRIPTION", "WELCOME_CHANNELS",
                "ONBOARDING_CHANNELS", "BOT_NICKNAME",
            ],
            variable => Assert.DoesNotContain($"vars.{LiveRestoreValues.Prefix}{variable} ", s_called, StringComparison.Ordinal));

    /// <summary>The test waits for the restore, and the report for both.</summary>
    [Fact]
    public void The_live_test_waits_for_the_restore()
    {
        Assert.Contains("\n    needs: restore\n", Job(s_callers[0], "live"), StringComparison.Ordinal);
        Assert.Contains("\n    needs: [restore, live]\n", Job(s_callers[0], "report"), StringComparison.Ordinal);
    }

    /// <summary>A live test and the restore after one never run at the same time: both workflows wait in one line.</summary>
    [Fact]
    public void The_live_test_and_the_restore_take_turns()
        => Assert.Single(s_callers.Select(caller => Assert.Single(WorkflowGroup().Matches(caller)).Groups[1].Value).Distinct(StringComparer.Ordinal));

    /// <summary>A job with a group of its own would wait for the run it is in, which holds that group.</summary>
    [Fact]
    public void No_job_has_a_concurrency_group_of_its_own()
        => Assert.All((string[])[.. s_callers, s_called], workflow => Assert.DoesNotMatch(JobGroup(), workflow));

    /// <summary>
    /// The restore that follows a run has secrets, so it may not check out what that run was for. With no commit named, GitHub
    /// gives it the default branch.
    /// </summary>
    [Fact]
    public void The_restore_names_no_commit_to_check_out()
        => Assert.DoesNotMatch(@"(?m)^\s*(ref|inputs):|head_sha|head_branch|head_repository", s_callers[1] + s_called);

    /// <summary>The document lists every variable.</summary>
    [Fact]
    public void Every_variable_is_in_the_document()
    {
        var document = Text("docs", "LIVE-TEST-RESTORE.md");

        Assert.All(s_variables, variable => Assert.Contains($"`{variable}`", document, StringComparison.Ordinal));
    }

    private static string Text(params string[] path) => File.ReadAllText(RepoRoot.File(path));

    /// <summary>The live test's step that puts the intents back.</summary>
    /// <returns>Its text, up to the next step.</returns>
    private static string IntentsStep()
        => Regex.Match(s_callers[0], @"^      - name: The bots' intents are back on\n.*?(?=^      - |\z)", RegexOptions.Multiline | RegexOptions.Singleline).Value;

    private static string Job(string workflow, string name)
        => Regex.Match(workflow, $@"^  {name}:\n.*?(?=^  [\w-]+:\n|\z)", RegexOptions.Multiline | RegexOptions.Singleline).Value;

    [GeneratedRegex(@"^concurrency:\n  group: (\S+)\n  cancel-in-progress: false\n  queue: max$", RegexOptions.Multiline)]
    private static partial Regex WorkflowGroup();

    [GeneratedRegex(@"^ +concurrency:", RegexOptions.Multiline)]
    private static partial Regex JobGroup();

    [GeneratedRegex(@"^      ([A-Z0-9_]+):\n        required: false$", RegexOptions.Multiline)]
    private static partial Regex DeclaredSecret();
}
