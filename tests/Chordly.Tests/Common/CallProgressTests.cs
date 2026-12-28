using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Common;

/// <summary>Progress notifications and cancellation for the long scans (R-017).</summary>
public class CallProgressTests
{
    private sealed class Collector : IProgress<ProgressNotificationValue>
    {
        public List<ProgressNotificationValue> Values { get; } = [];

        public void Report(ProgressNotificationValue value)
        {
            lock (Values)
            {
                Values.Add(value);
            }
        }
    }

    private static string Page(int number, int count = 100)
        => "[" + string.Join(',', Enumerable.Range(0, count).Select(i => FakeDiscordHandler.MessageJson(999000000000000000 - (ulong)(number * 1000 + i), ChannelId, "hello " + i))) + "]";

    /// <summary>
    /// Pages of messages whose second page comes after a pause, so the client is still waiting for the answer when the first progress
    /// notification arrives (a notification that lands after the answer is dropped by the client).
    /// </summary>
    private static FakeDiscordHandler SlowSecondPage()
    {
        var pages = 0;
        return new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", _ =>
        {
            var number = Interlocked.Increment(ref pages);
            if (number > 1)
            {
                Thread.Sleep(400);
            }

            return (System.Net.HttpStatusCode.OK, Page(number));
        });
    }

    [Theory]
    [InlineData("search_messages", "searchText", "zzz", 500)]
    [InlineData("read_messages", "repliesToMessageId", "5", MessageListText.ReplyScanDepth)]
    public async Task A_message_scan_reports_progress_to_a_client_that_asked_for_it(string tool, string argument, string value, int total)
    {
        var discord = SlowSecondPage();
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        var progress = new Collector();

        var result = await server.Client.CallToolAsync(
            tool,
            new Dictionary<string, object?> { [argument] = value, ["channelId"] = ChannelId.ToString() },
            progress,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.NotEmpty(progress.Values);
        var first = progress.Values[0];
        Assert.Equal(100, first.Progress);
        Assert.Equal(total, first.Total);
        Assert.Equal("Read 100 messages", first.Message);
    }

    [Fact]
    public async Task A_scan_with_no_progress_token_sends_nothing_and_still_works()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", Page(1));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "search_messages", ("searchText", "zzz"), ("channelId", ChannelId.ToString()), ("limit", 100));

        Assert.False(isError, text);
    }

    [Fact]
    public async Task The_role_member_scan_reports_how_many_members_it_has_gone_through()
    {
        const ulong role = 600000000000000002;
        var members = "[" + string.Join(',', Enumerable.Range(0, 1000).Select(i => FakeDiscordHandler.MemberJson(100000000000000000 + (ulong)i, "u" + i, roles: "\"1\""))) + "]";
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(GuildId, "@everyone", position: 0)},{FakeDiscordHandler.RoleJson(role, "Guests", position: 1)}]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles/member-counts", $$"""{"{{role}}":5}""")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members", request =>
            {
                if (!request.PathAndQuery.Contains("after=", StringComparison.Ordinal))
                {
                    return (System.Net.HttpStatusCode.OK, members);
                }

                Thread.Sleep(400);
                return (System.Net.HttpStatusCode.OK, "[]");
            });
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        var progress = new Collector();

        var result = await server.Client.CallToolAsync(
            "get_members",
            new Dictionary<string, object?> { ["roleId"] = role.ToString() },
            progress,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEqual(true, result.IsError);
        Assert.NotEmpty(progress.Values);
        var first = progress.Values[0];
        Assert.Equal(1000, first.Progress);
        Assert.Equal("Scanned 1000 members, 0 have the role so far", first.Message);
    }

    [Fact]
    public void Nothing_is_wanted_without_a_progress_token_and_a_cancelled_call_stops_at_the_question()
    {
        Assert.False(CallProgress.WantsReport(CancellationToken.None));

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => CallProgress.WantsReport(cancelled.Token));
    }

    [Fact]
    public async Task A_cancelled_call_stops_a_channel_search_before_it_asks_discord_for_more()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", Page(1));
        var rest = discord.CreateClient();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ChannelSearch.RunAsync(rest, new(ChannelId), "zzz", 500, cancelled.Token));

        Assert.True(discord.Requests.Count <= 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelling_between_pages_ends_a_scan_without_reading_the_rest(bool search)
    {
        using var cancel = new CancellationTokenSource();
        var pages = 0;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages", _ =>
        {
            var page = ++pages;
            if (page == 2)
            {
                cancel.Cancel();
            }

            return (System.Net.HttpStatusCode.OK, "[" + string.Join(',', Enumerable.Range(0, 100).Select(i => FakeDiscordHandler.MessageJson(999000000000000000 - (ulong)(page * 1000 + i), ChannelId, "m"))) + "]");
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => _ = search
                ? await ChannelSearch.RunAsync(discord.CreateClient(), new(ChannelId), "zzz", 1000, cancel.Token)
                : (object)await MessageReader.ScanAfterAsync(discord.CreateClient(), new(ChannelId), new(5), 1000, "test", cancel.Token));

        Assert.True(pages <= 3, $"the scan went on to page {pages}");
    }
}
