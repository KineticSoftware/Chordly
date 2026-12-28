using System.Text.Json;
using Chordly.Benchmarks.Harness;
using Chordly.Channels;
using Chordly.Common;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>The text of list_channels, against what NetCord's objects say about the same answer.</summary>
public class ChannelListTests
{
    private const ulong Info = 1;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FakeDiscordHandler Server(string channels)
        => new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", channels);

    private static string Json(ulong id, int type, string name, ulong? parent = null, int position = 0)
        => FakeDiscordHandler.ChannelJson(id, type, GuildId, name, parent, position);

    private static Task<string> ReadAsync(
        RestClient rest, ulong guild = GuildId, string? label = null, ulong? category = null, string? nameContains = null, CancellationToken? token = null)
        => ChannelList.ReadAsync(rest, new(guild), label, category is { } id ? new(id) : null, nameContains, token ?? Token);

    /// <summary>The answer built the plain way, from objects.</summary>
    private static string Expected(IEnumerable<IGuildChannel> channels)
    {
        var lines = channels.OrderBy(c => c.Position ?? int.MinValue).Select(c => $"- {ChannelDescriptions.TypeName(c)} channel: {c.Name} (ID: {c.Id})").ToList();
        return lines.Count == 0 ? "No channels match." : $"Retrieved {lines.Count} channels:\n{string.Join('\n', lines)}";
    }

    [Fact]
    public async Task The_answer_is_the_one_the_channels_give_as_objects()
    {
        using var rest = CannedDiscord.CreateClient();
        var channels = await rest.GetGuildChannelsAsync(Fixtures.GuildId, cancellationToken: Token);
        var category = ChannelFixtures.Id(3);

        Assert.Equal(Expected(channels), await ReadAsync(rest, Fixtures.GuildId));
        Assert.Equal(Expected(channels.Where(c => c.Name.Contains("CHANNEL-1", StringComparison.OrdinalIgnoreCase))), await ReadAsync(rest, Fixtures.GuildId, nameContains: "CHANNEL-1"));
        Assert.Equal(Expected(channels.Where(c => ChannelDescriptions.ParentIdOf(c)?.Value == category)), await ReadAsync(rest, Fixtures.GuildId, category: category));
        foreach (var label in new[] { "TEXT", "NEWS", "VOICE", "STAGE", "FORUM", "MEDIA", "CATEGORY", "THREAD" })
        {
            Assert.Equal(Expected(channels.Where(c => ChannelDescriptions.TypeName(c) == label)), await ReadAsync(rest, Fixtures.GuildId, label));
        }
    }

    [Fact]
    public async Task Every_type_has_the_name_and_the_category_it_has_as_an_object()
    {
        // Every number up to one past the last type NetCord knows, so unknown types are among them. All say they are in a category.
        var numbers = Enumerable.Range(0, (int)Enum.GetValues<ChannelType>().Max() + 2);
        var json = $"[{Json(Info, 4, "Info")},{string.Join(',', numbers.Select(n => Json((ulong)(100 + n), n, $"type {n}", Info)))}]";
        using var rest = Server(json).CreateClient();
        var channels = await rest.GetGuildChannelsAsync(GuildId, cancellationToken: Token);

        Assert.Equal(Expected(channels), await ReadAsync(rest));
        Assert.Equal(Expected(channels.Where(c => ChannelDescriptions.ParentIdOf(c)?.Value == Info)), await ReadAsync(rest, category: Info));
    }

    [Fact]
    public async Task Channels_are_in_position_order_and_equal_positions_keep_Discords_order()
    {
        var json = $$"""
            [{{Json(9, 0, "c", position: 2)}},{{Json(8, 0, "a", position: 1)}},{{Json(7, 0, "b", position: 1)}},{{Json(6, 0, "below zero", position: -1)}},
             {"id":"5","type":0,"name":"null","position":null},{"id":"4","type":0,"name":"missing"}]
            """;
        using var rest = Server(json).CreateClient();

        var text = await ReadAsync(rest);

        Assert.Equal(
            "Retrieved 6 channels:\n- TEXT channel: null (ID: 5)\n- TEXT channel: missing (ID: 4)\n- TEXT channel: below zero (ID: 6)\n"
            + "- TEXT channel: a (ID: 8)\n- TEXT channel: b (ID: 7)\n- TEXT channel: c (ID: 9)",
            text);
        Assert.Equal(Expected(await rest.GetGuildChannelsAsync(GuildId, cancellationToken: Token)), text);
    }

    [Fact]
    public async Task Many_channels_with_equal_positions_keep_Discords_order()
    {
        // More than a few: a short list is sorted in a way that never swaps equal ones.
        using var rest = Server($"[{string.Join(',', Enumerable.Range(1, 200).Select(i => Json((ulong)i, 0, $"channel {i}", position: i % 3)))}]").CreateClient();

        Assert.Equal(Expected(await rest.GetGuildChannelsAsync(GuildId, cancellationToken: Token)), await ReadAsync(rest));
    }

    [Fact]
    public async Task Escaped_characters_and_emoji_in_a_name_are_shown_and_searched_as_text()
    {
        using var rest = Server($"[{Json(1, 0, """caf\u00e9-\ud83c\udf89-\"x\"-🎮""")},{Json(2, 0, "plain")}]").CreateClient();

        Assert.Equal("Retrieved 1 channels:\n- TEXT channel: café-🎉-\"x\"-🎮 (ID: 1)", await ReadAsync(rest, nameContains: "É-🎉-\""));
    }

    [Fact]
    public async Task The_filters_apply_together_and_an_empty_answer_says_why()
    {
        using var rest = Server($"[{Json(Info, 4, "Info")},{Json(2, 0, "General", Info)},{Json(3, 2, "General voice", Info)},{Json(4, 0, "general")}]").CreateClient();

        Assert.Equal("Retrieved 1 channels:\n- TEXT channel: General (ID: 2)", await ReadAsync(rest, label: "TEXT", category: Info, nameContains: "gen"));
        Assert.Equal("No channels match.", await ReadAsync(rest, label: "STAGE"));
        Assert.Equal("The server has no channels.", await ReadAsync(Server("[]").CreateClient()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(999)]
    public async Task Only_a_category_of_the_server_is_taken_as_one(ulong category)
    {
        using var rest = Server($"[{Json(Info, 4, "Info")},{Json(2, 0, "General", Info)}]").CreateClient();

        var error = await Assert.ThrowsAsync<McpException>(() => ReadAsync(rest, category: category));

        Assert.Equal($"Category {category} was not found in server {GuildId}.", error.Message);
        await Assert.ThrowsAsync<McpException>(() => ReadAsync(Server("[]").CreateClient(), category: category));
    }

    [Fact]
    public async Task The_request_is_the_one_NetCord_sends()
    {
        var discord = Server("[]");
        using var rest = discord.CreateClient();

        await rest.GetGuildChannelsAsync(GuildId, cancellationToken: Token);
        await ReadAsync(rest);

        Assert.Equal(2, discord.Requests.Count);
        Assert.Equal(discord.Requests[0], discord.Requests[1]);
    }

    [Fact]
    public async Task An_answer_with_no_body_is_an_error_and_not_a_server_without_channels()
        => await Assert.ThrowsAsync<JsonException>(() => ReadAsync(Server(string.Empty).CreateClient()));

    [Fact]
    public async Task Cancelling_stops_the_request_that_is_under_way()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var discord = Server("[]");
        discord.Override = _ =>
        {
            cancel.Cancel();
            return null;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadAsync(discord.CreateClient(), token: cancel.Token));
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_list_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var discord = new FakeDiscordHandler { Override = _ => FakeDiscordHandler.LimitUsedUp() };
        using var rest = discord.CreateClient();
        await rest.GetGuildChannelsAsync(GuildId, cancellationToken: cancel.Token);

        var read = ReadAsync(rest, token: cancel.Token);

        // The fake answers at once, so a read that is not held back has already sent its request, and the limit lasts an hour.
        Assert.False(read.IsCompleted);
        Assert.Single(discord.Requests);
        await cancel.CancelAsync();

        // Bounded, so a request that does not listen to the token fails here instead of waiting out the hour.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(10), Token));
    }
}
