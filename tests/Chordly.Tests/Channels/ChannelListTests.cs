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

    /// <summary>The answer for these channels in this order, built the plain way.</summary>
    private static string Answer(IEnumerable<IGuildChannel> channels)
    {
        var lines = channels.Select(c => $"- {ChannelDescriptions.TypeName(c)} channel: {c.Name} (ID: {c.Id})").ToList();
        return lines.Count == 0 ? "No channels match." : $"Retrieved {lines.Count} channels:\n{string.Join('\n', lines)}";
    }

    /// <summary>The order of Discord's sidebar, worked out from objects.</summary>
    private static List<IGuildChannel> Sidebar(IReadOnlyList<IGuildChannel> channels)
    {
        var categories = channels.OfType<CategoryGuildChannel>().OrderBy(c => c.Position ?? int.MinValue).ThenBy(c => c.Id).ToList();
        var ids = categories.Select(c => c.Id).ToHashSet();

        // Zero is for the channels that name no category.
        var inside = channels.Where(c => c is not CategoryGuildChannel).ToLookup(c => ChannelDescriptions.ParentIdOf(c)?.Value ?? 0);

        IEnumerable<IGuildChannel> In(ulong category) => inside[category]
            .OrderBy(c => c is VoiceGuildChannel or StageGuildChannel)
            .ThenBy(c => c.Position ?? int.MinValue)
            .ThenBy(c => c.Id);

        var unlisted = inside.Select(group => group.Key).Where(key => !ids.Contains(key)).Order();
        return [.. unlisted.SelectMany(In), .. categories.SelectMany(category => In(category.Id).Prepend(category))];
    }

    /// <summary>A server with every case the order has to settle, listed by Discord in no useful order.</summary>
    private static FakeDiscordHandler Sidebar()
        => Server($$"""
            [{{Json(30, 0, "in second", 20)}},{{Json(31, 2, "talk", 10)}},{{Json(34, 13, "show", 10)}},{{Json(32, 0, "later", 10, 5)}},
             {{Json(33, 0, "sooner", 10, 2)}},{{Json(21, 4, "Also second", position: 2)}},{{Json(20, 4, "Second", position: 2)}},
             {{Json(10, 4, "First", position: 1)}},{{Json(7, 0, "in 999", 999, 9)}},{{Json(6, 2, "loose voice")}},
             {{Json(9, 0, "in 998", 998, 10)}},{{Json(11, 0, "also in 999", 999, 11)}},
             {{Json(5, 0, "loose", position: 9)}},{{Json(41, 0, "in unplaced", 40)}},{"id":"40","type":4,"name":"Unplaced"},
             {"id":"8","type":0,"name":"unplaced","position":null}]
            """);

    /// <summary>The lines of an answer without their heading, as the names in order.</summary>
    private static string[] Names(string answer)
        => [.. answer.Split('\n').Skip(1).Select(line => line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..line.LastIndexOf(" (ID: ", StringComparison.Ordinal)])];

    [Fact]
    public async Task The_answer_is_the_one_the_channels_give_as_objects()
    {
        using var rest = CannedDiscord.CreateClient();
        var channels = Sidebar(await rest.GetGuildChannelsAsync(Fixtures.GuildId, cancellationToken: Token));
        var category = ChannelFixtures.Id(3);

        Assert.Equal(Answer(channels), await ReadAsync(rest, Fixtures.GuildId));
        Assert.Equal(Answer(channels.Where(c => c.Name.Contains("CHANNEL-1", StringComparison.OrdinalIgnoreCase))), await ReadAsync(rest, Fixtures.GuildId, nameContains: "CHANNEL-1"));
        Assert.Equal(Answer(channels.Where(c => ChannelDescriptions.ParentIdOf(c)?.Value == category)), await ReadAsync(rest, Fixtures.GuildId, category: category));
        foreach (var label in new[] { "TEXT", "NEWS", "VOICE", "STAGE", "FORUM", "MEDIA", "CATEGORY", "THREAD" })
        {
            Assert.Equal(Answer(channels.Where(c => ChannelDescriptions.TypeName(c) == label)), await ReadAsync(rest, Fixtures.GuildId, label));
        }
    }

    [Fact]
    public async Task Every_type_has_the_name_it_has_as_an_object_and_is_listed_in_its_category()
    {
        // Every number up to one past the last type NetCord knows, so unknown types are among them. All say they are in a category.
        var numbers = Enumerable.Range(0, (int)Enum.GetValues<ChannelType>().Max() + 2);
        var json = $"[{Json(Info, 4, "Info")},{string.Join(',', numbers.Select(n => Json((ulong)(100 + n), n, $"type {n}", Info)))}]";
        using var rest = Server(json).CreateClient();
        var channels = await rest.GetGuildChannelsAsync(GuildId, cancellationToken: Token);

        // The second category is the type that is one, so it is in none itself.
        var categories = channels.Where(c => c is CategoryGuildChannel).OrderBy(c => c.Id).ToList();
        var inside = channels.Except(categories).OrderBy(c => c is VoiceGuildChannel or StageGuildChannel).ThenBy(c => c.Id).ToList();

        Assert.Equal(Answer([categories[0], .. inside, .. categories.Skip(1)]), await ReadAsync(rest));
        Assert.Equal(Answer(inside), await ReadAsync(rest, category: Info));
    }

    [Fact]
    public async Task Channels_are_in_the_order_of_Discords_sidebar()
    {
        Assert.Equal(
            [
                "unplaced", "loose", "loose voice",
                "in 998",
                "in 999", "also in 999",
                "Unplaced", "in unplaced",
                "First", "sooner", "later", "talk", "show",
                "Second", "in second",
                "Also second",
            ],
            Names(await ReadAsync(Sidebar().CreateClient())));
    }

    [Theory]
    [InlineData("TEXT", null, new[] { "unplaced", "loose", "in 998", "in 999", "also in 999", "in unplaced", "sooner", "later", "in second" })]
    [InlineData("VOICE", null, new[] { "loose voice", "talk" })]
    [InlineData("CATEGORY", null, new[] { "Unplaced", "First", "Second", "Also second" })]
    [InlineData(null, 10UL, new[] { "sooner", "later", "talk", "show" })]
    public async Task A_filtered_list_keeps_the_sidebars_order_without_the_categories_it_leaves_out(string? label, ulong? category, string[] expected)
        => Assert.Equal(expected, Names(await ReadAsync(Sidebar().CreateClient(), label: label, category: category)));

    [Fact]
    public async Task Many_channels_with_equal_positions_are_in_ID_order()
    {
        // Enough that the sort swaps them about, with IDs that do not rise with the place in Discord's list.
        var json = string.Join(',', Enumerable.Range(0, 200).Select(i => Json((ulong)(1 + (i * 73 % 200)), 0, $"channel {i}", (ulong)(1001 + (i % 4)), i % 3)));
        var categories = string.Join(',', Enumerable.Range(1001, 3).Select(i => Json((ulong)i, 4, $"category {i}", position: i % 2)));
        using var rest = Server($"[{json},{categories}]").CreateClient();

        Assert.Equal(Answer(Sidebar(await rest.GetGuildChannelsAsync(GuildId, cancellationToken: Token))), await ReadAsync(rest));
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
