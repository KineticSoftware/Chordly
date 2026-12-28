using System.Globalization;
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
        var text = RoleMembers.Describe([], "Mods (ID: 1)", total: 3, after: new(7), scanned: RoleMembers.MaxScan, last: new(99));

        Assert.Equal(
            "None of the 20000 members scanned after 7 have the role Mods (ID: 1).\n3 members have this role in total."
                + "\nStopped after scanning 20000 members (up to ID 99), not the whole list: call again with after=99 to continue.",
            text);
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
    public async Task A_scan_from_a_cursor_does_not_end_at_the_total_because_earlier_holders_are_not_seen()
    {
        var (text, pages) = await ScanAsync(Server(total: 1, Page(501, 1000, 600), Page(1501, 1)), limit: 10, after: 500);

        Assert.Equal(["?limit=1000&after=500", "?limit=1000&after=1500"], pages);
        Assert.StartsWith("Retrieved 1 members", text, StringComparison.Ordinal);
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
        discord.Override = r => r.PathAndQuery.Split('?')[0].EndsWith($"/{list}", StringComparison.Ordinal) ? UsedUp() : null;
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

    /// <summary>An empty list that was the last request Discord allows for an hour.</summary>
    private static HttpResponseMessage UsedUp()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") };
        response.Headers.Add("X-RateLimit-Bucket", "abc");
        response.Headers.Add("X-RateLimit-Limit", "10");
        response.Headers.Add("X-RateLimit-Remaining", "0");
        response.Headers.Add("X-RateLimit-Reset-After", "3600");
        response.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        return response;
    }
}
