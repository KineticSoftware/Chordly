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

    private static async Task<(LiveRoleLimits Left, List<string> Requests)> AskAsync(HttpMethod? refused)
    {
        var fake = new FakeDiscordHandler
        {
            Override = request => request.Method == refused ? Answer(HttpStatusCode.TooManyRequests, "0")
                : request.Method == HttpMethod.Delete ? new(HttpStatusCode.NoContent)
                : Answer(HttpStatusCode.OK, request.Method == HttpMethod.Post ? "240" : "900"),
        };
        using LiveLimits limits = new(fake);
        using var rest = LiveBot.CreateClient(FakeDiscordHandler.Token, limits);

        var left = await LiveRoleLimits.AskAsync(rest, limits, "1", "a role");

        return (left, [.. fake.Requests.Select(request => $"{request.Method} {request.PathAndQuery}")]);
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string left)
    {
        HttpResponseMessage answer = new(status) { Content = new StringContent($$"""{"id":"{{Role}}"}""") };
        foreach (var (name, value) in new[] { ("Bucket", "roles"), ("Limit", "1000"), ("Remaining", left), ("Reset-After", "86400"), ("Reset", "0") })
        {
            answer.Headers.Add("X-RateLimit-" + name, value);
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            answer.Headers.Add("X-RateLimit-Scope", "user");
            answer.Headers.Add("Retry-After", "86");
        }

        return answer;
    }
}
