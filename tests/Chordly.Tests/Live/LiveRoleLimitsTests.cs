using System.Net;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>Whether a run starts, and edits roles, by what Discord says it still takes.</summary>
public class LiveRoleLimitsTests
{
    private const string Role = "600000000000000001";

    [Theory]
    [InlineData(LiveRoleLimits.NewNeeded, LiveRoleLimits.EditsNeeded, true, true)]
    [InlineData(LiveRoleLimits.NewNeeded, LiveRoleLimits.EditsNeeded - 1, true, false)]
    [InlineData(LiveRoleLimits.NewNeeded - 1, LiveRoleLimits.EditsNeeded, false, true)]
    [InlineData(null, null, true, true)]
    public void Just_enough_is_enough_and_so_is_no_answer(int? made, int? edits, bool runs, bool editsRoles)
    {
        var left = new LiveRoleLimits(made, edits);

        Assert.Equal((runs, editsRoles), (left.NoRun is null, left.NoEdits is null));
    }

    [Fact]
    public async Task It_reads_both_from_a_role_that_it_takes_away_again()
    {
        var (left, requests) = await AskAsync(refused: null);

        Assert.Equal(new LiveRoleLimits(240, 900), left);
        Assert.Equal(["POST /guilds/1/roles", $"PATCH /guilds/1/roles/{Role}", $"DELETE /guilds/1/roles/{Role}"], requests);
    }

    [Fact]
    public async Task No_edit_left_is_none_and_the_role_is_still_taken_away()
    {
        var (left, requests) = await AskAsync(HttpMethod.Patch);

        Assert.Equal(new LiveRoleLimits(240, 0), left);
        Assert.Equal($"DELETE /guilds/1/roles/{Role}", requests[^1]);
    }

    [Fact]
    public async Task No_new_role_left_is_none_and_nothing_else_is_asked()
    {
        var (left, requests) = await AskAsync(HttpMethod.Post);

        Assert.Equal(new LiveRoleLimits(0, null), left);
        Assert.Equal(["POST /guilds/1/roles"], requests);
    }

    /// <summary>How many roles the test bot made and edited in a rehearsal, the refused edits included.</summary>
    /// <param name="discord">The made-up Discord.</param>
    internal static (int New, int Edits) Count(FakeDiscordHandler discord)
        => (discord.Requests.Count(request => request.Method == HttpMethod.Post && request.PathAndQuery.EndsWith("/roles", StringComparison.Ordinal)),
            discord.Requests.Count(request => request.Method == HttpMethod.Patch && request.PathAndQuery.Contains("/roles/", StringComparison.Ordinal)));

    [Fact]
    public async Task What_was_read_still_counts_when_the_role_cannot_be_deleted()
    {
        var (left, _) = await AskAsync(refused: null, deleted: HttpStatusCode.InternalServerError);

        Assert.Equal(new LiveRoleLimits(240, 900), left);
    }

    [Fact]
    public async Task A_short_limit_is_waited_for_and_not_taken_for_none_left()
    {
        var tries = 0;
        var (left, requests) = await AskAsync(refused: null, first: () => ++tries == 1 ? Answer(HttpStatusCode.TooManyRequests, "0", reset: "0.1", retry: "0") : null);

        Assert.Equal(new LiveRoleLimits(240, 900), left);
        Assert.Equal(4, requests.Count);
    }

    [Fact]
    public async Task A_failed_request_is_one_failed_line_and_the_run_goes_on_with_its_edits()
    {
        var run = await RequireAsync(new FakeDiscordHandler { Override = request => IsRole(request) ? new(HttpStatusCode.InternalServerError) : null });

        Assert.Equal(Outcome.Failed, Assert.Single(run.Steps).Outcome);
        Assert.Null(run.NoRoleEdits);
    }

    [Fact]
    public async Task With_too_few_edits_the_run_goes_on_without_them_and_with_too_few_new_roles_it_ends()
    {
        var few = await RequireAsync(new FakeDiscordHandler { Override = request => IsRole(request) ? Answer(HttpStatusCode.OK, request.Method == HttpMethod.Post ? "240" : "3") : null });
        var none = await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => RequireAsync(new FakeDiscordHandler { Override = request => IsRole(request) ? Answer(HttpStatusCode.OK, "3") : null }));

        Assert.Contains("3 more times", few.NoRoleEdits, StringComparison.Ordinal);
        Assert.Empty(few.Steps);
        Assert.Contains("make 3 more roles", none.Message, StringComparison.Ordinal);
    }

    /// <summary>Asks one bot, and holds a run to the answer.</summary>
    /// <param name="fake">What answers the bot.</param>
    /// <returns>The run.</returns>
    private static async Task<LiveRun> RequireAsync(FakeDiscordHandler fake)
    {
        fake.On(HttpMethod.Get, "/users/@me/guilds", """[{"id":"1"}]""");
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var run = LiveRun.ForUnitTest(server.Client);
        LiveSmokeTests.RequireRoles(run, await LiveBotPool.ChooseAsync([new LiveTestBot(1, FakeDiscordHandler.Token)], 0, "1", "a role", _ => new LiveLimits(fake)));
        return run;
    }

    private static async Task<(LiveRoleLimits Left, List<string> Requests)> AskAsync(
        HttpMethod? refused, HttpStatusCode deleted = HttpStatusCode.NoContent, Func<HttpResponseMessage?>? first = null)
    {
        var fake = new FakeDiscordHandler
        {
            Override = request => first?.Invoke() is { } early ? early : request.Method == refused ? Answer(HttpStatusCode.TooManyRequests, "0")
                : request.Method == HttpMethod.Delete ? new(deleted)
                : Answer(HttpStatusCode.OK, request.Method == HttpMethod.Post ? "240" : "900"),
        };
        using LiveLimits limits = new(fake);
        using var rest = LiveBot.CreateClient(FakeDiscordHandler.Token, limits);

        var left = await LiveRoleLimits.AskAsync(rest, limits, "1", "a role");

        return (left, [.. fake.Requests.Select(request => $"{request.Method} {request.PathAndQuery}")]);
    }

    /// <summary>Whether a request is about roles, and not about which servers the bot is in.</summary>
    /// <param name="request">The request.</param>
    /// <returns>True when it is.</returns>
    private static bool IsRole(FakeDiscordHandler.Recorded request) => request.PathAndQuery.Contains("/roles", StringComparison.Ordinal);

    /// <summary>Discord's answer to a request about a role.</summary>
    /// <param name="status">Its status.</param>
    /// <param name="left">How many requests of the kind are left.</param>
    /// <param name="reset">In how many seconds the count starts anew.</param>
    /// <param name="retry">After how many seconds to try again, when it refuses.</param>
    /// <returns>The answer.</returns>
    internal static HttpResponseMessage Answer(HttpStatusCode status, string left, string reset = "86400", string retry = "86")
    {
        HttpResponseMessage answer = new(status) { Content = new StringContent($$"""{"id":"{{Role}}"}""") };
        foreach (var (name, value) in new[] { ("Bucket", "roles"), ("Limit", "1000"), ("Remaining", left), ("Reset-After", reset), ("Reset", "0") })
        {
            answer.Headers.Add("X-RateLimit-" + name, value);
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            answer.Headers.Add("X-RateLimit-Scope", "user");
            answer.Headers.Add("Retry-After", retry);
        }

        return answer;
    }
}
