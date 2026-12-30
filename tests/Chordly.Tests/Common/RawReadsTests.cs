using System.Globalization;
using System.Text;
using System.Text.Json;
using Chordly.Benchmarks.Harness;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Members;
using Chordly.Server;
using Chordly.Tests.Support;
using NetCord;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Common;

/// <summary>
/// The reads that take Discord's JSON instead of NetCord's objects, checked against what NetCord's objects give: the same text,
/// from the same request.
/// </summary>
public class RawReadsTests
{
    private const string AwkwardName = @"Zo\u00eb \""quoted\"" \\ \ud83c\udf80";

    [Theory]
    [InlineData(1000, null)]
    [InlineData(100, 200_000_000_000_000_000UL)]
    public async Task A_member_page_reads_as_it_did_from_NetCords_objects(int limit, ulong? after)
    {
        using var rest = CannedDiscord.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;

        var text = await MemberLookup.PageAsync(rest, new(Fixtures.GuildId), limit, after is { } id ? new(id) : null, cancellation);

        Assert.Equal(MemberText.List("members", await NetCordPageAsync(rest, Fixtures.GuildId, limit, after, cancellation)), text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(5UL)]
    public async Task A_member_page_is_asked_for_as_NetCord_asked_and_reads_awkward_members_the_same(ulong? after)
    {
        var members = $$"""
            [{"user":{"id":"11","username":"{{AwkwardName}}","discriminator":"0","global_name":"{{AwkwardName}}","avatar":null,"bot":true},
              "nick":"{{AwkwardName}}","roles":[],"joined_at":null,"deaf":false,"mute":false},
             {"user":{"id":"12","username":"plain","discriminator":"0","global_name":null,"avatar":null},"roles":[],"joined_at":null,"deaf":false,"mute":false},
             {"user":{"id":"13","username":"empty","discriminator":"0","global_name":"","avatar":null},"nick":null,"roles":[],"joined_at":null,"deaf":false,"mute":false}]
            """;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/members", members);
        var rest = discord.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;

        var expected = MemberText.List("members", await NetCordPageAsync(rest, GuildId, 7, after, cancellation));
        var text = await MemberLookup.PageAsync(rest, new(GuildId), 7, after is { } id ? new(id) : null, cancellation);

        Assert.Equal(expected, text);
        Assert.Equal(discord.Requests[0].PathAndQuery, discord.Requests[1].PathAndQuery);
    }

    [Fact]
    public async Task A_channels_overwrites_name_the_roles_NetCords_objects_name()
    {
        using var rest = CannedDiscord.CreateClient();
        var cancellation = TestContext.Current.CancellationToken;
        var channel = (IGuildChannel)await rest.GetChannelAsync(Fixtures.ChannelId, cancellationToken: cancellation);
        var roles = await rest.GetGuildRolesAsync(Fixtures.GuildId, cancellationToken: cancellation);

        var text = await ChannelDetails.ReadAsync(rest, new(Fixtures.GuildId), new(Fixtures.ChannelId), cancellation);

        var named = channel.PermissionOverwrites.Values.Where(o => o.Type == PermissionOverwriteType.Role).ToList();
        Assert.NotEmpty(named);
        Assert.All(named, o => Assert.Contains($"- Role {roles.Single(r => r.Id == o.Id).Name} (ID: {o.Id})\n", text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_role_name_is_read_with_its_escapes_and_a_role_Discord_does_not_list_is_unknown()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/7", $$"""
                {"id":"7","type":0,"guild_id":"{{GuildId}}","name":"den","position":0,"permission_overwrites":[
                 {"id":"21","type":0,"allow":"0","deny":"0"},{"id":"22","type":0,"allow":"0","deny":"0"}]}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $$"""[{"id":"21","name":"{{AwkwardName}}"}]""");

        var text = await ChannelDetails.ReadAsync(discord.CreateClient(), new(GuildId), new(7), TestContext.Current.CancellationToken);

        Assert.Contains("Role Zoë \"quoted\" \\ 🎀 (ID: 21)", text, StringComparison.Ordinal);
        Assert.Contains("Role (unknown) (ID: 22)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_server_overview_reads_as_it_did_from_NetCords_objects()
    {
        using var rest = CannedDiscord.CreateClient();

        await AssertSameOverviewAsync(rest, Fixtures.GuildId);
    }

    [Theory]
    [InlineData("""{"approximate_member_count":null,"premium_subscription_count":null,"description":null""")]
    [InlineData("""{"description":"" """)]
    [InlineData("""{"approximate_member_count":3,"premium_subscription_count":2,"description":"Zo\u00eb \"here\"","verification_level":99""")]
    public async Task The_server_overview_treats_missing_empty_and_unknown_values_as_NetCord_did(string start)
    {
        var rest = OverviewServer(start, out var discord).CreateClient();

        await AssertSameOverviewAsync(rest, GuildId);

        var asked = discord.Requests.Where(r => r.PathAndQuery.StartsWith($"/guilds/{GuildId}?", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, asked.Count);
        Assert.Equal(asked[0].PathAndQuery, asked[1].PathAndQuery);
    }

    [Fact]
    public async Task A_server_answer_without_a_body_is_an_error()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}", string.Empty);

        await Assert.ThrowsAsync<JsonException>(
            () => ServerDescriptions.ReadOverviewAsync(new StringBuilder(), discord.CreateClient(), new(GuildId), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_server_read_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = new FakeDiscordHandler
        {
            Override = _ =>
            {
                var answer = FakeDiscordHandler.LimitUsedUp();
                answer.Content = new StringContent($$"""{"id":"{{GuildId}}","name":"Den","owner_id":"5","roles":[],"emojis":[],"stickers":[],"features":[]}""");
                return answer;
            },
        };
        using var rest = discord.CreateClient();
        await rest.GetGuildAsync(GuildId, withCounts: true, cancellationToken: cancel.Token);

        await AssertHeldBackAsync(ServerDescriptions.ReadOverviewAsync(new StringBuilder(), rest, new(GuildId), cancel.Token), discord, sent: 1, cancel);
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_member_page_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = new FakeDiscordHandler { Override = _ => FakeDiscordHandler.LimitUsedUp() };
        using var rest = discord.CreateClient();
        await rest.GetGuildUsersAsync(GuildId).ToListAsync(cancel.Token);

        await AssertHeldBackAsync(MemberLookup.PageAsync(rest, new(GuildId), 10, after: null, cancel.Token), discord, sent: 1, cancel);
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_role_names_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = new FakeDiscordHandler
        {
            Override = r => r.PathAndQuery.EndsWith("/roles", StringComparison.Ordinal) ? FakeDiscordHandler.LimitUsedUp() : null,
        }.On(HttpMethod.Get, "/channels/7", $$"""
            {"id":"7","type":0,"guild_id":"{{GuildId}}","name":"den","position":0,"permission_overwrites":[{"id":"21","type":0,"allow":"0","deny":"0"}]}
            """);
        using var rest = discord.CreateClient();
        await rest.GetGuildRolesAsync(GuildId, cancellationToken: cancel.Token);

        // The channel itself is read first; only the roles wait.
        await AssertHeldBackAsync(ChannelDetails.ReadAsync(rest, new(GuildId), new(7), cancel.Token), discord, sent: 2, cancel);
    }

    /// <summary>
    /// A read that shares NetCord's bucket is not sent, and gives up when it is cancelled. The fake answers at once and the limit
    /// lasts an hour, so a read that is not held back has already finished.
    /// </summary>
    private static async Task AssertHeldBackAsync(Task read, FakeDiscordHandler discord, int sent, CancellationTokenSource cancel)
    {
        Assert.False(read.IsCompleted);
        Assert.Equal(sent, discord.Requests.Count);
        await cancel.CancelAsync();

        // Bounded, so a request that does not listen to the token fails here instead of waiting out the hour.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    private static FakeDiscordHandler OverviewServer(string start, out FakeDiscordHandler discord)
    {
        var levels = start.Contains("verification_level", StringComparison.Ordinal) ? string.Empty : "\"verification_level\":1,";
        discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}", $$"""
                {{start}},"id":"{{GuildId}}","name":"Den","owner_id":"5",{{levels}}"default_message_notifications":1,"explicit_content_filter":2,
                 "roles":[],"emojis":[],"features":[],"premium_tier":3,"preferred_locale":"en-GB","stickers":[]}
                """)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", "[]")
            .On(HttpMethod.Get, "/users/5", """{"id":"5","username":"owner","discriminator":"0","avatar":null}""");
        return discord;
    }

    /// <summary>Runs <c>get_server</c>'s overview and writes the same from NetCord's objects, the way it was written before.</summary>
    private static async Task AssertSameOverviewAsync(RestClient rest, ulong id)
    {
        var cancellation = TestContext.Current.CancellationToken;
        var guild = await rest.GetGuildAsync(id, withCounts: true, cancellationToken: cancellation);
        var channels = await ChannelCounts.GetAsync(rest, new(id), cancellation);
        var owner = await rest.GetUserAsync(guild.OwnerId, cancellationToken: cancellation);
        var expected = new StringBuilder().Append(
            CultureInfo.InvariantCulture,
            $"Server Name: {guild.Name}\nServer ID: {guild.Id}\nOwner: {owner.Username}\nCreated On: {guild.CreatedAt:yyyy-MM-dd}\nMembers: {guild.ApproximateUserCount}\n");
        expected.Append(
            CultureInfo.InvariantCulture,
            $"Channels:\n - Text: {channels.Text}\n - Announcement: {channels.Announcement}\n - Forum: {channels.Forum}\n - Media: {channels.Media}\n - Voice: {channels.Voice}\n - Stage: {channels.Stage}\n - Categories: {channels.Categories}\n");
        expected.Append(
            CultureInfo.InvariantCulture,
            $"Boosts:\n - Count: {guild.PremiumSubscriptionCount}\n - Tier: {guild.PremiumTier}\nSettings:\n - Verification level: {guild.VerificationLevel}\n - Default notifications: {guild.DefaultMessageNotificationLevel}\n - Content filter: {guild.ContentFilter}\n - Locale: {guild.PreferredLocale}");
        if (!string.IsNullOrEmpty(guild.Description))
        {
            expected.Append(CultureInfo.InvariantCulture, $"\nDescription: {guild.Description}");
        }

        var overview = await ServerDescriptions.ReadOverviewAsync(new StringBuilder(), rest, new(id), cancellation);

        Assert.Equal(expected.ToString(), overview.ToString().ReplaceLineEndings("\n"));
    }

    private static ValueTask<List<GuildUser>> NetCordPageAsync(RestClient rest, ulong guild, int limit, ulong? after, CancellationToken cancellationToken)
        => rest.GetGuildUsersAsync(guild, new PaginationProperties<ulong> { From = after, Direction = after is null ? null : PaginationDirection.After, BatchSize = limit })
            .Take(limit).ToListAsync(cancellationToken);
}
