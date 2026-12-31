using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chordly.Tests.Support;
using NetCord;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// The server steps of the live run against a made-up server: every text they look for is one the tools write, nothing is left, and
/// the settings are put back also when a step goes wrong.
/// </summary>
public class LiveServerRehearsalTests
{
    [Fact]
    public async Task Every_step_passes_and_the_server_is_as_it_was()
    {
        var fake = new LiveServerFake();
        var before = Settings(fake);

        var run = await RehearseAsync(fake);

        Assert.Empty(run.Steps.Where(LiveRun.Fails).Select(step => $"{step.Tool}: {step.Step}: {step.Outcome}: {step.Note}"));
        Assert.Empty(run.Steps.Where(step => step.Outcome == Outcome.Skipped).Select(step => step.Note));
        Assert.Equal(0, fake.Left);
        Assert.Equal(before, Settings(fake));
        Assert.Equal("Old name", LiveJson.Text(fake.Member, "nick"));
        Assert.Equal((LiveRoleLimits.ServerNew, LiveRoleLimits.ServerEdits - 1), LiveRoleLimitsTests.Count(fake.Discord)); // no picture from an address here
    }

    /// <summary>A bot that is new to the server has less than a page of entries, and they are still checked one by one.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_new_bots_short_audit_log_is_checked_exactly()
    {
        var run = await RehearseAsync(new LiveServerFake(logged: 0));

        Assert.Empty(run.Steps.Where(LiveRun.Fails).Select(step => $"{step.Tool}: {step.Step}: {step.Outcome}: {step.Note}"));
        Assert.Equal(Outcome.Passed, Assert.Single(run.Steps, step => step.Step == "the entries before the newest").Outcome);
        Assert.Equal(Outcome.Passed, Assert.Single(run.Steps, step => step.Step == "that they are older, and the bot's").Outcome);
        Assert.Contains("more than a page old", Assert.Single(run.Steps, step => step.Outcome == Outcome.Skipped).Note, StringComparison.Ordinal);
    }

    /// <summary>When Discord has no older entry, the check has nothing to look at, which fails it.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_log_without_older_entries_fails()
    {
        var fake = new LiveServerFake();
        var answer = fake.Discord.Override!;
        fake.Discord.Override = request => request.PathAndQuery.Contains("audit-logs?user_id=", StringComparison.Ordinal) && request.PathAndQuery.EndsWith("&limit=100", StringComparison.Ordinal) && request.PathAndQuery.Contains("&before=", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"audit_log_entries":[]}""") }
            : answer(request);

        var run = await RehearseAsync(fake);

        Assert.Contains(run.Steps.Where(LiveRun.Fails), step => step.Step == "the entries before the newest" && step.Note.StartsWith("Discord has none", StringComparison.Ordinal));
    }

    /// <summary>One entry that the tool leaves out, or shows in place of another, fails the step, whether the page is full or not.</summary>
    /// <param name="logged">How many older entries there are.</param>
    /// <param name="another">Whether another entry is in its place.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(0, false)]
    [InlineData(250, false)]
    [InlineData(250, true)]
    public async Task An_entry_that_the_tool_leaves_out_is_noticed(int logged, bool another)
    {
        var fake = new LiveServerFake(logged);
        var answer = fake.Discord.Override!;
        fake.Discord.Override = request =>
        {
            var page = answer(request);
            if (page is null || !request.PathAndQuery.Contains("audit-logs?user_id=", StringComparison.Ordinal) || !request.PathAndQuery.Contains("&limit=100&before=", StringComparison.Ordinal))
            {
                return page;
            }

            // The tool's request has the limit before the entry, and the one that is made without a tool has it after.
            using var reader = new StreamReader(page.Content.ReadAsStream(TestContext.Current.CancellationToken));
            var log = JsonNode.Parse(reader.ReadToEnd())!;
            var entries = log["audit_log_entries"]!.AsArray();
            if (another)
            {
                entries[1]!["id"] = "1";
            }
            else
            {
                entries.RemoveAt(1);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(log.ToJsonString()) };
        };

        var run = await RehearseAsync(fake);

        Assert.Contains(run.Steps.Where(LiveRun.Fails), step => step.Step is "the entries before the newest" or "that they are older, and the bot's");
    }

    [Fact]
    public async Task Without_edits_of_roles_the_rest_is_still_checked_and_the_report_says_what_is_not()
    {
        var fake = new LiveServerFake();
        var before = Settings(fake);

        var run = await RehearseAsync(fake, noRoleEdits: "none left");

        Assert.Empty(run.Steps.Where(LiveRun.Fails).Select(step => $"{step.Tool}: {step.Step}: {step.Outcome}: {step.Note}"));
        Assert.All(run.Steps.Where(step => step.Outcome == Outcome.Skipped), step => Assert.EndsWith(": none left", step.Note, StringComparison.Ordinal));
        Assert.Contains(run.Steps, step => step.Step == "sync only");
        Assert.Equal((LiveRoleLimits.ServerNew, 0), LiveRoleLimitsTests.Count(fake.Discord));
        Assert.Equal(0, fake.Left);
        Assert.Equal(before, Settings(fake));
    }

    [Fact]
    public async Task A_refused_setting_is_one_failure_and_the_rest_is_tried_and_put_back()
    {
        var fake = new LiveServerFake();
        var before = Settings(fake);
        fake.Refused[$"PUT /guilds/{GuildId}/incident-actions"] = (HttpStatusCode.BadRequest, FakeDiscordHandler.Error(50035, "Invalid Form Body"));

        var run = await RehearseAsync(fake);

        Assert.All(run.Steps.Where(LiveRun.Fails), step => Assert.Contains("pause", step.Step, StringComparison.Ordinal));
        Assert.Contains(run.Steps, LiveRun.Fails);
        Assert.Equal(before, Settings(fake));
        Assert.Equal(0, fake.Left);
    }

    [Theory]
    [InlineData("/widget", "ten edits", HttpStatusCode.TooManyRequests, 0)]
    [InlineData("/widget", "ten edits", HttpStatusCode.OK, 3)]
    [InlineData("/welcome-screen", "100 edits", HttpStatusCode.TooManyRequests, 0)]
    [InlineData("/welcome-screen", "100 edits", HttpStatusCode.OK, 7)]
    public async Task What_discord_takes_too_few_edits_of_is_left_out(string part, string limit, HttpStatusCode status, int left)
    {
        var fake = new LiveServerFake();
        var before = Settings(fake);
        var answer = fake.Discord.Override!;
        fake.Discord.Override = request => request.Method == HttpMethod.Patch && request.PathAndQuery.EndsWith(part, StringComparison.Ordinal) ? LiveServerFake.Limited(status, left) : answer(request);

        var run = await RehearseAsync(fake);

        Assert.Empty(run.Steps.Where(LiveRun.Fails).Select(step => step.Step));
        Assert.Contains(limit, Assert.Single(run.Steps, step => step.Outcome == Outcome.Skipped).Note, StringComparison.Ordinal);
        Assert.Single(fake.Discord.Requests, request => request.Method == HttpMethod.Patch && request.PathAndQuery.EndsWith(part, StringComparison.Ordinal));
        AssertExcused(run, part == "/widget" ? "widget" : "welcomeScreen");
        Assert.Equal(before, Settings(fake));
    }

    [Fact]
    public async Task Taking_the_rules_channels_permission_away_does_not_wait_for_hours()
    {
        var fake = new LiveServerFake();
        var answer = fake.Discord.Override!;
        fake.Discord.Override = request => IsTakenAway(request.Method, request.PathAndQuery) ? LiveServerFake.Limited(HttpStatusCode.TooManyRequests, left: 0) : answer(request);

        var run = await RehearseAsync(fake, TimeSpan.FromSeconds(2)).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Contains("could not be taken away", Assert.Single(run.Steps, LiveRun.Fails).Note, StringComparison.Ordinal);
        Assert.Single(fake.Discord.Requests, request => IsTakenAway(request.Method, request.PathAndQuery));

        static bool IsTakenAway(HttpMethod method, string path)
            => method == HttpMethod.Delete && path.EndsWith($"/channels/555000000000000001/permissions/{LiveServerFake.BotId}", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Parts_are_edited_when_discord_takes_just_enough_edits_of_them()
    {
        var fake = new LiveServerFake();
        FirstEdit(fake, "/widget", () => LiveServerFake.Limited(HttpStatusCode.OK, left: 4));
        FirstEdit(fake, "/welcome-screen", () => LiveServerFake.Limited(HttpStatusCode.OK, left: 8));

        var run = await RehearseAsync(fake);

        Assert.DoesNotContain(run.Steps, step => step.Outcome == Outcome.Skipped);
        Assert.Contains(run.Steps, step => step is { Step: "widget off", Outcome: Outcome.Passed });
        Assert.Contains(run.Steps, step => step is { Step: "the welcome screen off", Outcome: Outcome.Passed });
    }

    [Fact]
    public async Task A_widget_that_cannot_be_edited_is_one_failure_and_the_steps_after_it_are_made()
    {
        var fake = new LiveServerFake();
        var before = Settings(fake);
        FirstEdit(fake, "/widget", () => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") });

        var run = await RehearseAsync(fake);

        Assert.Contains("left out", Assert.Single(run.Steps, LiveRun.Fails).Note, StringComparison.Ordinal);
        Assert.Contains(fake.Discord.Requests, request => request.Method == HttpMethod.Put && request.PathAndQuery.EndsWith("/onboarding", StringComparison.Ordinal));
        AssertExcused(run, "widget");
        Assert.Equal(before, Settings(fake));
    }

    [Fact]
    public async Task Nothing_is_changed_when_a_setting_cannot_be_read_first()
    {
        var fake = new LiveServerFake();
        fake.Refused[$"GET /guilds/{GuildId}/onboarding"] = (HttpStatusCode.Forbidden, FakeDiscordHandler.Error(50013, "Missing Permissions"));

        var run = await RehearseAsync(fake);

        Assert.Contains(run.Steps, step => step.Outcome == Outcome.Failed && step.Note.StartsWith("Nothing was changed", StringComparison.Ordinal));
        Assert.DoesNotContain(fake.Discord.Requests, request => request.Method == HttpMethod.Patch && request.PathAndQuery == $"/guilds/{GuildId}");
    }

    [Fact]
    public async Task A_template_that_is_not_the_runs_own_is_left_alone()
    {
        var fake = new LiveServerFake();
        var theirs = JsonNode.Parse("""{"code":"theirs","name":"Theirs"}""")!.AsObject();
        fake.Templates.Add(theirs);

        var run = await RehearseAsync(fake);

        Assert.Same(theirs, Assert.Single(fake.Templates));
        Assert.Contains(run.Steps, step => step.Tool == "save_template" && step.Outcome == Outcome.Skipped);
        Assert.Contains(run.Steps, step => step.Tool == "save_template" && step.Outcome == Outcome.Expected);
    }

    private static string Settings(LiveServerFake fake)
        => string.Join('\n', new JsonNode?[] { WithoutPauses(fake.Guild), fake.Widget, fake.Welcome, fake.Onboarding }.Select(part => part!.ToJsonString()));

    /// <summary>The server without its pauses: none, and two that are <c>null</c>, are the same.</summary>
    private static JsonObject WithoutPauses(JsonObject guild)
    {
        var copy = guild.DeepClone().AsObject();
        copy.Remove("incidents_data");
        return copy;
    }

    /// <summary>Has the first edit of a part answered in another way than the made-up server would.</summary>
    private static void FirstEdit(LiveServerFake fake, string part, Func<HttpResponseMessage> respond)
    {
        var answer = fake.Discord.Override!;
        var edited = false;
        fake.Discord.Override = request =>
        {
            if (edited || request.Method != HttpMethod.Patch || !request.PathAndQuery.EndsWith(part, StringComparison.Ordinal))
            {
                return answer(request);
            }

            edited = true;
            return respond();
        };
    }

    /// <summary>That a run which left a part out is not told off for parameters it did not use.</summary>
    private static void AssertExcused(LiveRun run, string parameter)
    {
        var schema = JsonElement.Parse($$"""{"type":"object","properties":{"{{parameter}}":{"type":"object","properties":{"enabled":{"type":"boolean"} } } } }""");
        Assert.Empty(run.Coverage.Problems([("edit_server", schema)], new Dictionary<string, string>()));
    }

    private static async Task<LiveRun> RehearseAsync(LiveServerFake fake, TimeSpan? patience = null, string? noRoleEdits = null)
    {
        await using var live = await TestMcpServer.StartAsync(fake.Discord, GuildId.ToString());
        await using var preview = await TestMcpServer.StartAsync(fake.Discord, GuildId.ToString(), configure: options => options.Preview = true);
        using LiveLimits limits = new(fake.Discord);
        using RestClient rest = new(new BotToken(FakeDiscordHandler.Token), new RestClientConfiguration { RequestHandler = limits });
        var run = LiveRun.Rehearse(live.Client, preview.Client, GuildId.ToString());
        if (noRoleEdits is not null)
        {
            run.LeaveOutRoleEdits(noRoleEdits);
        }

        await LiveSmokeTests.ServerStepsAsync(run, LiveServerFake.BotId.ToString(), GuildId.ToString(), rest, limits, patience);
        return run;
    }
}
