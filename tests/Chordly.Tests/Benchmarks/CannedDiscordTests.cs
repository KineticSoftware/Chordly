using System.Text.Json;
using Chordly.Benchmarks.Harness;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Benchmarks;

/// <summary>
/// The benchmarks' made-up server answers as Discord would: NetCord can read it, pages follow each other, and it stays within
/// Discord's limits. A broken page would look like a fast one.
/// </summary>
public sealed class CannedDiscordTests : IDisposable
{
    private readonly RestClient _rest = CannedDiscord.CreateClient();

    public void Dispose() => _rest.Dispose();

    [Fact]
    public async Task The_server_has_its_roles_emojis_stickers_and_member_count()
    {
        var guild = await _rest.GetGuildAsync(Fixtures.GuildId, withCounts: true, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(150, guild.Roles.Count);
        Assert.Equal(500, guild.Emojis.Count);
        Assert.Equal(60, guild.Stickers.Count);
        Assert.Equal(100_000, guild.ApproximateUserCount);
    }

    [Fact]
    public async Task Channels_are_of_every_type_and_within_the_limits_of_a_category()
    {
        var channels = await _rest.GetGuildChannelsAsync(Fixtures.GuildId, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(500, channels.Select(c => c.Id).Distinct().Count());
        Assert.Equal(
            ["AnnouncementGuildChannel", "CategoryGuildChannel", "ForumGuildChannel", "MediaForumGuildChannel", "StageGuildChannel", "TextGuildChannel", "VoiceGuildChannel"],
            channels.Select(c => c.GetType().Name).Distinct().Order(StringComparer.Ordinal));

        var parents = channels.Select(c => Chordly.Channels.ChannelDescriptions.ParentIdOf(c)?.Value).OfType<ulong>().ToList();
        Assert.True(parents.Count > 400, $"{parents.Count} channels are in a category.");
        Assert.Subset(channels.OfType<CategoryGuildChannel>().Select(c => c.Id).ToHashSet(), parents.ToHashSet());
        Assert.InRange(parents.CountBy(p => p).Max(p => p.Value), 1, 50);
    }

    [Fact]
    public async Task Channels_have_up_to_20_overwrites_for_known_roles_and_for_members()
    {
        var roles = (await _rest.GetGuildRolesAsync(Fixtures.GuildId, cancellationToken: TestContext.Current.CancellationToken)).Select(r => r.Id).ToHashSet();
        var channels = await _rest.GetGuildChannelsAsync(Fixtures.GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var one = (IGuildChannel)await _rest.GetChannelAsync(Fixtures.ChannelId, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(20, one.PermissionOverwrites.Count);
        Assert.Equal(20, channels.Single(c => c.Id == Fixtures.ChannelId).PermissionOverwrites.Count);
        Assert.Equal(0, channels.Min(c => c.PermissionOverwrites.Count));
        Assert.Equal(20, channels.Max(c => c.PermissionOverwrites.Count));
        Assert.Contains(one.PermissionOverwrites.Values, o => o.Type == PermissionOverwriteType.User);
        Assert.All(channels.SelectMany(c => c.PermissionOverwrites.Values).Where(o => o.Type == PermissionOverwriteType.Role), o => Assert.Contains(o.Id, roles));
    }

    [Fact]
    public async Task Member_pages_follow_each_other_in_order_of_id()
    {
        var members = await Members(from: null, batch: 1000).Take(2500).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2500, members.Count);
        Assert.True(members.Zip(members.Skip(1)).All(p => p.First.Id < p.Second.Id));
        Assert.Equal(members[100].Id, (await Members(members[99].Id, batch: 100).FirstAsync(TestContext.Current.CancellationToken)).Id);
        Assert.Equal(members[100].Id, (await Members(members[99].Id + 1, batch: 100).FirstAsync(TestContext.Current.CancellationToken)).Id);
    }

    [Fact]
    public async Task The_member_list_ends_after_the_last_member()
    {
        var last = await Members(MemberFixtures.Id(99_949), batch: 1000).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(50, last.Count);
        Assert.Equal(MemberFixtures.Id(99_999), last[^1].Id);
    }

    [Fact]
    public async Task Members_have_up_to_30_different_roles_and_about_8_on_average()
    {
        var known = (await _rest.GetGuildRolesAsync(Fixtures.GuildId, cancellationToken: TestContext.Current.CancellationToken)).Select(r => r.Id).ToHashSet();
        var members = await Members(from: null, batch: 1000).Take(5000).ToListAsync(TestContext.Current.CancellationToken);

        Assert.All(members, m => Assert.Equal(m.RoleIds.Count, m.RoleIds.Distinct().Count(known.Contains)));
        Assert.Equal(0, members.Min(m => m.RoleIds.Count));
        Assert.Equal(30, members.Max(m => m.RoleIds.Count));
        Assert.InRange(members.Average(m => m.RoleIds.Count), 7.5, 8.5);
    }

    [Fact]
    public async Task Role_counts_agree_with_the_member_list()
    {
        await using var answer = await _rest.SendRequestAsync(HttpMethod.Get, $"/guilds/{Fixtures.GuildId}/roles/member-counts", cancellationToken: TestContext.Current.CancellationToken);
        var counts = (await JsonSerializer.DeserializeAsync<Dictionary<string, int>>(answer, cancellationToken: TestContext.Current.CancellationToken))!;
        var scanned = await Members(from: null, batch: 1000).Take(20_000).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(149, counts.Count);
        Assert.DoesNotContain($"{Fixtures.GuildId}", counts.Keys);
        Assert.Equal(2_000, counts[$"{RoleFixtures.Scanned}"]);
        Assert.Equal(400, scanned.Count(m => m.RoleIds.Contains(RoleFixtures.Scanned)));
        Assert.Equal(Enumerable.Range(0, MemberFixtures.Total).Sum(i => MemberFixtures.Roles(i).Count()), counts.Values.Sum());
    }

    [Fact]
    public async Task Message_pages_go_back_in_time_and_the_messages_vary()
    {
        var messages = await Messages(from: null, batch: 100).Take(1000).ToListAsync(TestContext.Current.CancellationToken);

        Assert.True(messages.Zip(messages.Skip(1)).All(p => p.First.Id > p.Second.Id));
        Assert.InRange(messages.Select(m => m.Author.Id).Distinct().Count(), 200, 300);
        Assert.InRange(messages.Min(m => m.Content.Length), 1, 10);
        Assert.Equal(2000, messages.Max(m => m.Content.Length));
        Assert.InRange(messages.Count(m => m.Content.Contains(MessageFixtures.Searched, StringComparison.Ordinal)), 280, 390);
        Assert.Contains(messages, m => m.Embeds.Count > 0);
        Assert.Contains(messages, m => m.Attachments.Count > 0);
        Assert.Contains(messages, m => m.MentionedUsers.Count > 0);
        Assert.Contains(messages, m => m.Reactions.Count > 0);
        Assert.Contains(messages, m => m.ReferencedMessage is not null && m.MessageReference?.MessageId == m.ReferencedMessage.Id);
    }

    [Fact]
    public async Task Search_pages_are_answered_by_offset_and_every_hit_matches()
    {
        var first = await SearchAsync(offset: 0);
        var second = await SearchAsync(offset: 25);
        var last = await SearchAsync(offset: 9_990);

        Assert.Equal(10_000, first.GetProperty("total_results").GetInt32());
        Assert.Equal([25, 25, 10], new[] { first, second, last }.Select(p => p.GetProperty("messages").GetArrayLength()));
        var hits = new[] { first, second, last }.SelectMany(p => p.GetProperty("messages").EnumerateArray()).Select(g => g[0]).ToList();
        Assert.Equal(60, hits.Select(h => h.GetProperty("id").GetString()).Distinct().Count());
        Assert.All(hits, h => Assert.Contains(MessageFixtures.Searched, h.GetProperty("content").GetString()!, StringComparison.Ordinal));
        Assert.All(hits, h => Assert.False(h.TryGetProperty("reactions", out _)));
    }

    [Fact]
    public async Task Message_pages_join_without_a_gap_whatever_their_size()
    {
        var all = await Messages(from: null, batch: 100).Take(300).ToListAsync(TestContext.Current.CancellationToken);
        var small = await Messages(from: null, batch: 30).Take(300).ToListAsync(TestContext.Current.CancellationToken);
        var older = await Messages(all[99].Id, batch: 100).FirstAsync(TestContext.Current.CancellationToken);
        var between = await Messages(all[99].Id - 1, batch: 100).FirstAsync(TestContext.Current.CancellationToken);

        Assert.Equal(all.Select(m => m.Id), small.Select(m => m.Id));
        Assert.Single(all.Zip(all.Skip(1), (newer, next) => newer.Id - next.Id).Distinct());
        Assert.Equal(all[100].Id, older.Id);
        Assert.Equal(all[100].Id, between.Id);
    }

    [Theory]
    [InlineData("channels/333333333333333333/messages?limit=10&after=5")]
    [InlineData("channels/333333333333333333/messages?limit=10&around=5")]
    [InlineData("channels/333333333333333333/messages?limit=101")]
    [InlineData("guilds/444444444444444444/members?limit=10&before=5")]
    [InlineData("guilds/444444444444444444/members?limit=1001")]
    [InlineData("guilds/444444444444444444/messages/search?content=green&limit=26")]
    [InlineData("guilds/444444444444444444/messages/search?content=green&limit=0")]
    [InlineData("guilds/444444444444444444/bans")]
    public async Task A_request_without_a_canned_answer_fails(string request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/v10/" + request);
        using var discord = new CannedDiscord();

        await Assert.ThrowsAsync<InvalidOperationException>(() => discord.SendAsync(message, TestContext.Current.CancellationToken));
    }

    private IAsyncEnumerable<GuildUser> Members(ulong? from, int batch)
        => _rest.GetGuildUsersAsync(Fixtures.GuildId, new PaginationProperties<ulong> { From = from, Direction = from is null ? null : PaginationDirection.After, BatchSize = batch });

    private IAsyncEnumerable<RestMessage> Messages(ulong? from, int batch)
        => _rest.GetMessagesAsync(Fixtures.ChannelId, new PaginationProperties<ulong> { From = from, Direction = PaginationDirection.Before, BatchSize = batch });

    private async Task<JsonElement> SearchAsync(int offset)
    {
        await using var answer = await _rest.SendRequestAsync(HttpMethod.Get, $"/guilds/{Fixtures.GuildId}/messages/search", $"?content=green&limit=25&offset={offset}", cancellationToken: TestContext.Current.CancellationToken);
        return (await JsonDocument.ParseAsync(answer, cancellationToken: TestContext.Current.CancellationToken)).RootElement;
    }
}
