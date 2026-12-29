using System.Net;
using System.Text.Json;
using Chordly.Members;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Members;

/// <summary>Listing who has a role.</summary>
public class RoleMembersTests
{
    private const ulong Role = 600000000000000001;

    private const ulong UserId = 222222222222222222;

    private static MemberSummary Member { get; } = new(new(UserId), "dana", null, null, IsBot: false);

    [Fact]
    public void A_list_cut_at_the_limit_continues_after_the_last_holder_shown()
    {
        var text = RoleMembers.Describe([Member], "Mods (ID: 1)", total: 3, after: null, scanned: 2, last: null);

        Assert.StartsWith("Retrieved 1 members with the role Mods (ID: 1):\n- dana", text, StringComparison.Ordinal);
        Assert.EndsWith($"\n3 members have this role in total.\nThere are more: call again with after={UserId}.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scan_that_hit_its_bound_continues_after_the_last_member_scanned()
    {
        var text = RoleMembers.Describe([], "Mods (ID: 1)", total: null, after: new(7), scanned: RoleMembers.MaxScan, last: new(99));

        Assert.Equal(
            "None of the 20000 members scanned after 7 have the role Mods (ID: 1)."
                + "\nStopped after scanning 20000 members (up to ID 99), not the whole list: call again with after=99 to continue.",
            text);
    }

    [Fact]
    public void A_scan_from_the_start_without_the_counts_says_why_no_total_is_shown()
    {
        var text = RoleMembers.Describe([Member], "Mods (ID: 1)", total: null, after: null, scanned: 2, last: null);

        Assert.EndsWith(
            $"\nThe role's total is not shown: Discord limits how often it can be read.\nThere are more: call again with after={UserId}.",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_role_the_server_does_not_have_is_refused()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", "[]");

        var error = await Assert.ThrowsAsync<McpException>(() => RoleMembers.ListAsync(discord.CreateClient(), new(GuildId), new(Role), 10, null, TestContext.Current.CancellationToken));

        Assert.Equal($"Role {Role} was not found in server {GuildId}.", error.Message);
    }

    /// <summary>A server where each request for members gets the next of these pages.</summary>
    private static FakeDiscordHandler Server(int total, params string[] pages)
    {
        var next = 0;
        return new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(Role, "Mods")}]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles/member-counts", $$"""{"{{Role}}":{{total}}}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members", _ => (HttpStatusCode.OK, pages[next++]));
    }

    /// <summary>A page of members with IDs from <paramref name="first"/> on, of whom those in <paramref name="holders"/> have the role.</summary>
    private static string Page(ulong first, int count, params ulong[] holders)
        => $"[{string.Join(',', Enumerable.Range(0, count).Select(i => first + (ulong)i).Select(id => FakeDiscordHandler.MemberJson(id, $"user{id}", roles: holders.Contains(id) ? $"\"9\",\"{Role}\"" : "\"9\"")))}]";

    private static async Task<(string Text, string[] Pages)> ScanAsync(FakeDiscordHandler discord, int limit, ulong? after = null)
    {
        var text = await RoleMembers.ListAsync(discord.CreateClient(), new(GuildId), new(Role), limit, after is { } id ? new(id) : null, TestContext.Current.CancellationToken);
        return (text, [.. discord.Requests.Select(r => r.PathAndQuery).Where(p => p.Contains("/members", StringComparison.Ordinal)).Select(p => p[p.IndexOf('?')..])]);
    }

    [Fact]
    public async Task A_scan_asks_for_the_next_page_after_the_last_member_and_ends_at_a_page_that_is_not_full()
    {
        var (text, pages) = await ScanAsync(Server(total: 3, Page(1, 1000, 1000), Page(1001, 2, 1001)), limit: 10);

        Assert.Equal(["?limit=1000", "?limit=1000&after=1000"], pages);
        Assert.StartsWith($"Retrieved 2 members with the role Mods (ID: {Role}):\n- user1000 (ID: 1000)", text, StringComparison.Ordinal);
        Assert.EndsWith("- user1001 (ID: 1001) global name: none, nickname: none\n3 members have this role in total.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_page_after_a_full_one_ends_the_scan()
    {
        var (text, pages) = await ScanAsync(Server(total: 3, Page(1, 1000), "[]"), limit: 10);

        Assert.Equal(2, pages.Length);
        Assert.Equal($"None of the 1000 members scanned have the role Mods (ID: {Role}).\n3 members have this role in total.", text);
    }

    [Fact]
    public async Task An_answer_without_a_body_is_an_error_and_not_the_end_of_the_list()
    {
        var noRoles = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", string.Empty);

        await Assert.ThrowsAsync<JsonException>(() => ScanAsync(Server(total: 3, string.Empty), limit: 10));
        await Assert.ThrowsAsync<JsonException>(() => ScanAsync(Server(total: 3, Page(1, 1000, 5), string.Empty), limit: 10));
        await Assert.ThrowsAsync<JsonException>(() => ScanAsync(noRoles, limit: 10));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    public async Task A_scan_from_the_start_ends_once_every_holder_is_found(int limit)
    {
        var (text, pages) = await ScanAsync(Server(total: 2, Page(1, 1000, 3, 4)), limit);

        Assert.Single(pages);
        Assert.StartsWith("Retrieved 2 members", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_scan_from_a_cursor_reads_no_counts_and_does_not_end_at_the_total()
    {
        var discord = Server(total: 1, Page(501, 1000, 600), Page(1501, 1));

        var (text, pages) = await ScanAsync(discord, limit: 10, after: 500);

        Assert.Equal(["?limit=1000&after=500", "?limit=1000&after=1500"], pages);
        Assert.StartsWith("Retrieved 1 members", text, StringComparison.Ordinal);
        Assert.EndsWith("nickname: none", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => IsCounts(r));
    }

    /// <summary>Whether a request reads the role member counts.</summary>
    /// <param name="request">The request.</param>
    private static bool IsCounts(FakeDiscordHandler.Recorded request) => request.PathAndQuery.EndsWith("/roles/member-counts", StringComparison.Ordinal);

    /// <summary>What Discord sends when a rate limit refuses a request.</summary>
    /// <param name="scope">What the limit counts: <c>user</c>, <c>shared</c> or <c>global</c>.</param>
    /// <param name="retryAfter">When it allows the request again.</param>
    private static HttpResponseMessage RateLimited(string scope, TimeSpan retryAfter)
    {
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"message":"You are being rate limited."}""") };
        limited.Headers.Add("X-RateLimit-Scope", scope);
        limited.Headers.RetryAfter = new(retryAfter);
        return limited;
    }

    /// <summary>
    /// A lookup that can have no counts: either the answer before it was the last Discord allows for an hour, or Discord refuses this
    /// one with a rate limit. Waiting it out would take the hour, so the limit here only keeps a broken scan from hanging the run.
    /// </summary>
    /// <param name="refusedScope">The scope of the 429 Discord answers with, or null when NetCord knows that the limit is used up.</param>
    /// <param name="limit">How many holders to list at most.</param>
    /// <param name="page">The page of members the lookup gets.</param>
    private static async Task<(string Text, int CountsRequests)> ScanWithoutCountsAsync(string? refusedScope, int limit, string page)
    {
        var discord = Server(total: 1, Page(1, 2, 1), page);
        discord.Override = r =>
        {
            if (!IsCounts(r))
            {
                return null;
            }

            if (refusedScope is not null)
            {
                return RateLimited(refusedScope, TimeSpan.FromHours(1));
            }

            var last = FakeDiscordHandler.LimitUsedUp();
            last.Content = new StringContent($$"""{"{{Role}}":1}""");
            return last;
        };
        using var rest = discord.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        if (refusedScope is null)
        {
            await RoleMembers.ListAsync(rest, new(GuildId), new(Role), 10, null, cancellationToken);
        }
        else
        {
            // Takes the first page, so every case gives the lookup under test the same one.
            await rest.GetGuildUsersAsync(GuildId).ToListAsync(cancellationToken);
        }

        var text = await RoleMembers.ListAsync(rest, new(GuildId), new(Role), limit, null, cancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        return (text, discord.Requests.Count(IsCounts));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("user")]
    [InlineData("shared")]
    public async Task A_rate_limit_on_the_counts_is_not_waited_for_and_the_scan_runs_without_the_total(string? refusedScope)
    {
        var (text, countsRequests) = await ScanWithoutCountsAsync(refusedScope, limit: 10, Page(1, 3, 2, 3));

        Assert.StartsWith("Retrieved 2 members", text, StringComparison.Ordinal);
        Assert.EndsWith("\nThe role's total is not shown: Discord limits how often it can be read.", text, StringComparison.Ordinal);
        Assert.Equal(1, countsRequests);
    }

    [Fact]
    public async Task Without_the_counts_a_scan_that_finds_nobody_does_not_say_that_nobody_has_the_role()
    {
        var (text, _) = await ScanWithoutCountsAsync(refusedScope: null, limit: 10, Page(1, 3));

        Assert.Equal(
            $"None of the 3 members scanned have the role Mods (ID: {Role}).\nThe role's total is not shown: Discord limits how often it can be read.",
            text);
    }

    [Fact]
    public async Task Without_the_counts_a_list_cut_at_the_limit_still_says_where_to_continue()
    {
        var (text, _) = await ScanWithoutCountsAsync(refusedScope: null, limit: 1, Page(1, 3, 2, 3));

        Assert.EndsWith("There are more: call again with after=2.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_global_rate_limit_on_the_counts_is_waited_out_and_the_total_is_shown()
    {
        var discord = Server(total: 1, Page(1, 2, 1));
        var refused = 0;
        discord.Override = r => IsCounts(r) && refused++ == 0 ? RateLimited("global", TimeSpan.Zero) : null;

        var (text, _) = await ScanAsync(discord, limit: 10);

        Assert.EndsWith("\n1 members have this role in total.", text, StringComparison.Ordinal);
        Assert.Equal(2, discord.Requests.Count(IsCounts));
    }

    [Fact]
    public async Task Cancelling_stops_the_wait_for_the_counts()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = Server(total: 1, Page(1, 2, 1));
        discord.Override = r =>
        {
            if (!IsCounts(r))
            {
                return null;
            }

            cancel.Cancel();
            return RateLimited("global", TimeSpan.FromHours(1));
        };

        var scan = RoleMembers.ListAsync(discord.CreateClient(), new(GuildId), new(Role), 10, null, cancel.Token);

        // Bounded, so a wait that does not listen to the token fails here instead of lasting the hour.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Each_server_has_its_own_limit_for_the_counts()
    {
        const ulong other = 700000000000000001;
        var discord = Server(total: 1, Page(1, 2, 1), Page(1, 2, 1))
            .On(HttpMethod.Get, $"/guilds/{other}/roles", $"[{FakeDiscordHandler.RoleJson(Role, "Mods")}]")
            .On(HttpMethod.Get, $"/guilds/{other}/members", Page(1, 2, 1));
        discord.Override = r =>
        {
            if (!IsCounts(r))
            {
                return null;
            }

            var last = FakeDiscordHandler.LimitUsedUp();
            last.Content = new StringContent($$"""{"{{Role}}":1}""");
            return last;
        };
        using var rest = discord.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        await RoleMembers.ListAsync(rest, new(GuildId), new(Role), 10, null, cancellationToken);

        var text = await RoleMembers.ListAsync(rest, new(other), new(Role), 10, null, cancellationToken);

        Assert.EndsWith("\n1 members have this role in total.", text, StringComparison.Ordinal);
        Assert.Equal(2, discord.Requests.Count(IsCounts));
    }

    [Fact]
    public async Task A_refusal_of_the_counts_that_is_no_rate_limit_is_still_an_error()
    {
        var discord = Server(total: 1, Page(1, 2, 1))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles/member-counts", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);

        await Assert.ThrowsAsync<RestException>(() => ScanAsync(discord, limit: 10));
    }

    [Fact]
    public async Task A_holder_past_the_limit_on_a_later_page_ends_the_scan()
    {
        var (text, pages) = await ScanAsync(Server(total: 5, Page(1, 1000, 7), Page(1001, 1000, 1002)), limit: 1);

        Assert.Equal(2, pages.Length);
        Assert.EndsWith("There are more: call again with after=7.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_stops_a_page_request_that_is_under_way()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // The page is not full: after a full one the scan looks at the token itself, whether the request had it or not.
        var discord = Server(total: 3, Page(1, 2, 1));
        discord.Override = r =>
        {
            if (r.PathAndQuery.Contains("/members?", StringComparison.Ordinal))
            {
                cancel.Cancel();
            }

            return null;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RoleMembers.ListAsync(discord.CreateClient(), new(GuildId), new(Role), 10, null, cancel.Token));
    }

    [Theory]
    [InlineData("roles")]
    [InlineData("members")]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_scan_back_too(string list)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = Server(total: 3, Page(1, 2, 1));
        discord.Override = r => r.PathAndQuery.Split('?')[0].EndsWith($"/{list}", StringComparison.Ordinal) ? FakeDiscordHandler.LimitUsedUp() : null;
        using var rest = discord.CreateClient();
        if (list == "roles")
        {
            await rest.GetGuildRolesAsync(GuildId, cancellationToken: cancel.Token);
        }
        else
        {
            await rest.GetGuildUsersAsync(GuildId).ToListAsync(cancel.Token);
        }

        var scan = RoleMembers.ListAsync(rest, new(GuildId), new(Role), 10, null, cancel.Token);

        // The fake answers at once, so a scan that is not held back has already sent its request, and the limit lasts an hour.
        Assert.False(scan.IsCompleted);
        Assert.Single(discord.Requests, r => r.PathAndQuery.Split('?')[0].EndsWith($"/{list}", StringComparison.Ordinal));
        await cancel.CancelAsync();

        // Bounded, so a request that does not listen to the token fails here instead of waiting out the hour.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }
}
