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
    [InlineData(HttpStatusCode.TooManyRequests, 0)]
    [InlineData(HttpStatusCode.OK, 3)]
    public async Task The_widget_is_left_out_when_discord_takes_too_few_edits_of_it(HttpStatusCode status, int left)
    {
        var fake = new LiveServerFake();
        var before = Settings(fake);
        var answer = fake.Discord.Override!;
        fake.Discord.Override = request => request.Method == HttpMethod.Patch && request.PathAndQuery.EndsWith("/widget", StringComparison.Ordinal) ? WidgetEdited(status, left) : answer(request);

        var run = await RehearseAsync(fake);

        Assert.Empty(run.Steps.Where(LiveRun.Fails).Select(step => step.Step));
        Assert.Contains("ten edits", Assert.Single(run.Steps, step => step.Outcome == Outcome.Skipped).Note, StringComparison.Ordinal);
        Assert.Single(fake.Discord.Requests, request => request.Method == HttpMethod.Patch && request.PathAndQuery.EndsWith("/widget", StringComparison.Ordinal));
        AssertWidgetExcused(run);
        Assert.Equal(before, Settings(fake));
    }

    [Fact]
    public async Task The_widget_is_edited_when_discord_takes_just_enough_edits_of_it()
    {
        var fake = new LiveServerFake();
        FirstWidgetEdit(fake, () => WidgetEdited(HttpStatusCode.OK, left: 4));

        var run = await RehearseAsync(fake);

        Assert.DoesNotContain(run.Steps, step => step.Outcome == Outcome.Skipped);
        Assert.Contains(run.Steps, step => step is { Step: "widget off", Outcome: Outcome.Passed });
    }

    [Fact]
    public async Task A_widget_that_cannot_be_edited_is_one_failure_and_the_steps_after_it_are_made()
    {
        var fake = new LiveServerFake();
        var before = Settings(fake);
        FirstWidgetEdit(fake, () => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") });

        var run = await RehearseAsync(fake);

        Assert.Contains("left out", Assert.Single(run.Steps, LiveRun.Fails).Note, StringComparison.Ordinal);
        Assert.Contains(fake.Discord.Requests, request => request.Method == HttpMethod.Put && request.PathAndQuery.EndsWith("/onboarding", StringComparison.Ordinal));
        AssertWidgetExcused(run);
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

    /// <summary>Has the first edit of the widget answered in another way than the made-up server would.</summary>
    private static void FirstWidgetEdit(LiveServerFake fake, Func<HttpResponseMessage> respond)
    {
        var answer = fake.Discord.Override!;
        var edited = false;
        fake.Discord.Override = request =>
        {
            if (edited || request.Method != HttpMethod.Patch || !request.PathAndQuery.EndsWith("/widget", StringComparison.Ordinal))
            {
                return answer(request);
            }

            edited = true;
            return respond();
        };
    }

    /// <summary>That a run which left the widget out is not told off for parameters it did not use.</summary>
    private static void AssertWidgetExcused(LiveRun run)
    {
        var widget = JsonElement.Parse("""{"type":"object","properties":{"widget":{"type":"object","properties":{"enabled":{"type":"boolean"},"channelId":{"type":"string"}}}}}""");
        Assert.Empty(run.Coverage.Problems([("edit_server", widget)], new Dictionary<string, string>()));
    }

    /// <summary>Discord's answer to an edit of the widget, with how many more it takes this hour.</summary>
    private static HttpResponseMessage WidgetEdited(HttpStatusCode status, int left)
    {
        HttpResponseMessage answer = new(status) { Content = new StringContent("""{"message":"You are being rate limited.","retry_after":3600,"global":false}""") };
        answer.Headers.Add("X-RateLimit-Bucket", "widget");
        answer.Headers.Add("X-RateLimit-Limit", "10");
        answer.Headers.Add("X-RateLimit-Remaining", left.ToString());
        answer.Headers.Add("X-RateLimit-Reset-After", "3600");
        answer.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString());
        if (status == HttpStatusCode.TooManyRequests)
        {
            answer.Headers.Add("Retry-After", "3600");
            answer.Headers.Add("X-RateLimit-Scope", "user");
        }

        return answer;
    }

    private static async Task<LiveRun> RehearseAsync(LiveServerFake fake)
    {
        await using var live = await TestMcpServer.StartAsync(fake.Discord, GuildId.ToString());
        await using var preview = await TestMcpServer.StartAsync(fake.Discord, GuildId.ToString(), configure: options => options.Preview = true);
        using LiveLimits limits = new(fake.Discord);
        using RestClient rest = new(new BotToken(FakeDiscordHandler.Token), new RestClientConfiguration { RequestHandler = limits });
        var run = LiveRun.Rehearse(live.Client, preview.Client, GuildId.ToString());
        await LiveSmokeTests.ServerStepsAsync(run, LiveServerFake.BotId.ToString(), GuildId.ToString(), rest, limits);
        return run;
    }
}
