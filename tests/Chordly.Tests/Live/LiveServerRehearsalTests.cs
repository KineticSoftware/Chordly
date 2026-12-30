using System.Net;
using System.Text.Json.Nodes;
using Chordly.Tests.Support;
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

    private static async Task<LiveRun> RehearseAsync(LiveServerFake fake)
    {
        await using var live = await TestMcpServer.StartAsync(fake.Discord, GuildId.ToString());
        await using var preview = await TestMcpServer.StartAsync(fake.Discord, GuildId.ToString(), configure: options => options.Preview = true);
        using var rest = fake.Discord.CreateClient();
        var run = LiveRun.Rehearse(live.Client, preview.Client, GuildId.ToString());
        await LiveSmokeTests.ServerStepsAsync(run, LiveServerFake.BotId.ToString(), GuildId.ToString(), rest, download: false);
        return run;
    }
}
