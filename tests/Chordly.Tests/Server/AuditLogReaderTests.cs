using System.Globalization;
using Chordly.Server;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Server;

/// <summary>The audit log's action filter, paging request and walk through the entries.</summary>
public class AuditLogReaderTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("22", AuditLogEvent.GuildUserBanAdd)]
    [InlineData("guild_user_ban_add", AuditLogEvent.GuildUserBanAdd)]
    public void An_action_is_read_by_name_or_number(string? given, AuditLogEvent? expected)
        => Assert.Equal(expected, AuditLogReader.ParseAction(given));

    [Fact]
    public void An_unknown_action_is_refused()
        => Assert.Throws<McpException>(() => AuditLogReader.ParseAction("explode"));

    [Fact]
    public void A_target_asks_for_full_pages_because_Discord_cannot_filter_by_it()
    {
        Assert.Equal(5, AuditLogReader.Request(null, null, null, null, 5).BatchSize);
        Assert.Equal(AuditLogReader.MaxEntries, AuditLogReader.Request(null, null, null, 1, 5).BatchSize);
        Assert.Equal(9UL, AuditLogReader.Request(null, null, 9, null, 5).From);
        Assert.Equal(PaginationDirection.Before, AuditLogReader.Request(null, null, 9, null, 5).Direction);
    }

    [Fact]
    public async Task A_search_for_a_target_stops_after_the_most_entries_it_may_look_at()
    {
        var next = 1_000_000UL;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", _ => (System.Net.HttpStatusCode.OK, Page(ref next)));
        var request = AuditLogReader.Request(null, null, null, 12345, 5);

        var (entries, scanned, lastScanned) = await AuditLogReader.ScanAsync(discord.CreateClient(), new(GuildId), request, 12345, 5, TestContext.Current.CancellationToken);

        Assert.Empty(entries);
        Assert.Equal(AuditLogReader.MaxScan, scanned);
        Assert.Equal(1_000_000UL - AuditLogReader.MaxScan, lastScanned);
        Assert.EndsWith(
            "Checked the 1000 newest entries; older ones may match: pass before=" + lastScanned.ToString(CultureInfo.InvariantCulture) + " to go on.",
            AuditLogText.Result([.. await OneEntry()], 12345, 5, scanned, lastScanned),
            StringComparison.Ordinal);
    }

    /// <summary>One entry by a user Discord did not include, with nothing but its ID, time and action.</summary>
    /// <returns>The entries read back.</returns>
    private static async Task<List<RestAuditLogEntry>> OneEntry()
    {
        var next = 2UL;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", _ => (System.Net.HttpStatusCode.OK, Page(ref next)));
        var request = AuditLogReader.Request(null, null, null, null, 1);
        var (entries, _, _) = await AuditLogReader.ScanAsync(discord.CreateClient(), new(GuildId), request, null, 1, TestContext.Current.CancellationToken);
        return entries;
    }

    /// <summary>A full page of entries, each older than the one before.</summary>
    /// <param name="next">One more than the newest ID on the page; left at the oldest ID given out.</param>
    /// <returns>The page as Discord sends it.</returns>
    private static string Page(ref ulong next)
    {
        var items = new List<string>(AuditLogReader.MaxEntries);
        for (var i = 0; i < AuditLogReader.MaxEntries && next > 1; i++)
        {
            next--;
            items.Add($$"""{"id":"{{next}}","target_id":"999","user_id":"8","action_type":24,"changes":[],"reason":null}""");
        }

        return $$"""
            {"audit_log_entries":[{{string.Join(',', items)}}],"users":[],"webhooks":[],"integrations":[],"threads":[],"guild_scheduled_events":[],
             "auto_moderation_rules":[],"application_commands":[]}
            """;
    }

    [Fact]
    public async Task An_entry_by_a_user_Discord_did_not_send_is_still_attributed()
        => Assert.Contains("| user (8) | ", AuditLogText.Result(await OneEntry(), null, 5, 1, 1), StringComparison.Ordinal);
}
