using System.Net;
using System.Text.Json;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Tests.Support;
using Chordly.Tools.Channels;
using Microsoft.Extensions.Options;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Channels;

/// <summary>list_channels, get_channel, save_channel, delete_channel and reorder_channels.</summary>
public class ChannelToolsTests
{
    private const ulong CategoryId = 555000000000000001;

    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong OtherGuild = 999999999999999999;

    private const ulong RoleId = 600000000000000001;

    private const ulong UserId = 222222222222222222;

    private const ulong ThreadId = 800000000000000002;

    private const ulong ForumId = 800000000000000001;

    private const ulong StageId = 900000000000000001;

    private static string TextChannel(ulong id = ChannelId, string name = "general", ulong? parent = null, ulong guild = GuildId)
        => FakeDiscordHandler.ChannelJson(id, 0, guild, name, parent);

    private static string Category(ulong id = CategoryId, string name = "Info")
        => FakeDiscordHandler.ChannelJson(id, 4, GuildId, name);

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    private static string Voice(ulong id = 555000000000000002, string name = "Lounge")
        => FakeDiscordHandler.ChannelJson(id, 2, GuildId, name);

    private static string ChannelWithOverwrites()
        => $$$"""
        {"id":"{{{ChannelId}}}","type":0,"guild_id":"{{{GuildId}}}","name":"general","position":0,"parent_id":null,
         "permission_overwrites":[{"id":"{{{RoleId}}}","type":0,"allow":"1024","deny":"2048"},{"id":"{{{UserId}}}","type":1,"allow":"0","deny":"64"}]}
        """;

    private static FakeDiscordHandler WithRoles()
        => new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(RoleId, "Mods")}]");

    private static string StageInstance(string topic = "Town hall")
        => $$"""{"id":"900000000000000009","guild_id":"{{GuildId}}","channel_id":"{{StageId}}","topic":"{{topic}}","privacy_level":2,"discoverable_disabled":false}""";

    [Fact]
    public async Task Creating_a_text_channel_puts_it_in_the_category_with_the_given_settings()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{CategoryId}", Category())
            .On(HttpMethod.Post, $"/guilds/{GuildId}/channels", TextChannel(777000000000000001, "news", CategoryId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel",
            ("name", "news"), ("type", "text"), ("categoryId", CategoryId.ToString()), ("topic", "Announcements"), ("nsfw", true), ("slowmode", 10), ("position", 2));

        Assert.False(isError, text);
        Assert.Contains("Created text channel: news (ID: 777000000000000001)", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal("news", body.GetProperty("name").GetString());
        Assert.Equal(0, body.GetProperty("type").GetInt32());
        Assert.Equal("Announcements", body.GetProperty("topic").GetString());
        Assert.True(body.GetProperty("nsfw").GetBoolean());
        Assert.Equal(10, body.GetProperty("rate_limit_per_user").GetInt32());
        Assert.Contains(CategoryId.ToString(), body.GetProperty("parent_id").ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("text", 0)]
    [InlineData("announcement", 5)]
    [InlineData("voice", 2)]
    [InlineData("stage", 13)]
    [InlineData("forum", 15)]
    [InlineData("media", 16)]
    [InlineData("category", 4)]
    public async Task Every_channel_type_is_created_with_its_discord_type(string type, int expected)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/channels", TextChannel());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("name", "x"), ("type", type));

        Assert.False(isError, text);
        Assert.Equal(expected, Body(discord, "POST").GetProperty("type").GetInt32());
    }

    [Fact]
    public async Task Creating_a_channel_passes_the_reason_on_for_the_audit_log()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild, configure: options => options.Preview = true);

        var (_, text) = await CallAsync(server, "save_channel", ("name", "x"), ("type", "text"), ("reason", "für später"));

        Assert.Contains("Audit log reason: für später", text, StringComparison.Ordinal); // preview mode shows what would be sent
    }

    [Fact]
    public async Task Creating_a_voice_channel_sends_bitrate_and_user_limit()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/channels", Voice());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("name", "Lounge"), ("type", "voice"), ("bitrate", 64000), ("userLimit", 5));

        Assert.False(isError, text);
        Assert.Contains("Created voice channel: Lounge", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal(64000, body.GetProperty("bitrate").GetInt32());
        Assert.Equal(5, body.GetProperty("user_limit").GetInt32());
    }

    [Theory]
    [InlineData("name", null, "name is required")]
    [InlineData("type", "x", "type is required")]
    public async Task Creating_needs_a_name_and_a_type(string missing, string? _, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var args = missing == "name" ? new (string, object?)[] { ("type", "text") } : [("name", "x")];

        var (isError, text) = await CallAsync(server, "save_channel", args);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("slowmode", 21601, "between 0 and 21600")]
    [InlineData("userLimit", 100, "between 0 and 99")]
    [InlineData("bitrate", 100, "at least 8000")]
    public async Task Creating_rejects_out_of_range_numbers_without_calling_discord(string field, int value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("name", "x"), ("type", "voice"), (field, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Creating_an_unknown_type_or_a_nested_category_is_refused()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var bad = await CallAsync(server, "save_channel", ("name", "x"), ("type", "thread"));
        var nested = await CallAsync(server, "save_channel", ("name", "x"), ("type", "category"), ("categoryId", CategoryId.ToString()));
        var postFields = await CallAsync(server, "save_channel", ("name", "x"), ("type", "text"), ("archived", true));

        Assert.Contains("type must be one of", bad.Text, StringComparison.Ordinal);
        Assert.Contains("cannot be put inside another category", nested.Text, StringComparison.Ordinal);
        Assert.Contains("use create_thread", postFields.Text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Creating_needs_a_server_when_there_is_no_default()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());

        var (isError, text) = await CallAsync(server, "save_channel", ("name", "x"), ("type", "text"));

        Assert.True(isError);
        Assert.Contains("guildId is required", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Creating_reports_the_permission_the_bot_is_missing()
    {
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Post, $"/guilds/{GuildId}/channels", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("name", "x"), ("type", "text"));

        Assert.True(isError);
        Assert.Contains("This tool needs: Manage Channels", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_channels_shows_type_name_and_id()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{Voice()},{TextChannel()},{Category()}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_channels");

        Assert.False(isError, text);
        Assert.Contains("Retrieved 3 channels", text, StringComparison.Ordinal);
        Assert.Contains($"- TEXT channel: general (ID: {ChannelId})", text, StringComparison.Ordinal);
        Assert.Contains("- VOICE channel: Lounge", text, StringComparison.Ordinal);
        Assert.Contains("- CATEGORY channel: Info", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_channels_filters_by_name_type_and_category()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels",
            $"[{Category()},{TextChannel(1, "General", CategoryId)},{TextChannel(2, "dup")},{TextChannel(3, "dup")},{Voice()}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var byName = await CallAsync(server, "list_channels", ("nameContains", "GENERAL"));
        var many = await CallAsync(server, "list_channels", ("nameContains", "dup"));
        var none = await CallAsync(server, "list_channels", ("nameContains", "nope"));
        var voice = await CallAsync(server, "list_channels", ("type", "voice"));
        var inside = await CallAsync(server, "list_channels", ("parentId", CategoryId.ToString()));
        var unknown = await CallAsync(server, "list_channels", ("parentId", "12345"));
        var badType = await CallAsync(server, "list_channels", ("type", "nonsense"));

        Assert.Contains("Retrieved 1 channels", byName.Text, StringComparison.Ordinal);
        Assert.Contains("General (ID: 1)", byName.Text, StringComparison.Ordinal);
        Assert.Contains("Retrieved 2 channels", many.Text, StringComparison.Ordinal);
        Assert.Equal("No channels match.", none.Text);
        Assert.Contains("Lounge", voice.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("general", voice.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("General", inside.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("dup", inside.Text, StringComparison.Ordinal);
        Assert.True(unknown.IsError);
        Assert.True(badType.IsError);
    }

    [Fact]
    public async Task A_refused_channel_list_says_what_Discord_answered()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", FakeDiscordHandler.Error(10004, "Unknown Guild"), HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_channels");

        Assert.True(isError);
        Assert.Contains("Unknown Guild (Discord error 10004)", text, StringComparison.Ordinal);
        Assert.Contains("the bot is not a member of it", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_the_channel_list_stops_its_request()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", "[]");
        discord.Override = _ =>
        {
            cancel.Cancel();
            return null;
        };
        var tools = new ChannelTools(discord.CreateClient(), new GuildResolver(Options.Create(new ChordlyOptions())), new NetCordReads(discord.CreateClient()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tools.ListChannels(DefaultGuild, cancellationToken: cancel.Token));
    }

    [Fact]
    public async Task Get_channel_describes_the_channel()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel(parent: CategoryId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Type: TEXT", text, StringComparison.Ordinal);
        Assert.Contains("Name: general", text, StringComparison.Ordinal);
        Assert.Contains("Topic: none", text, StringComparison.Ordinal);
        Assert.Contains($"Category ID: {CategoryId}", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_lists_the_permission_overwrites_with_role_names()
    {
        var overwrites = """[{"id":"555000000000000009","type":0,"allow":"1024","deny":"2048"},{"id":"222222222222222222","type":1,"allow":"0","deny":"2"}]""";
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general").Replace("\"permission_overwrites\":[]", $"\"permission_overwrites\":{overwrites}", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", channel)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(555000000000000009, "Mods")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Permission overwrites (2):", text, StringComparison.Ordinal);
        Assert.Contains("Role Mods (ID: 555000000000000009)", text, StringComparison.Ordinal);
        Assert.Contains("Allow: View Channels", text, StringComparison.Ordinal);
        Assert.Contains("Member (ID: 222222222222222222)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_channels_filters_by_every_channel_type_and_labels_news_and_media()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels",
            $"[{FakeDiscordHandler.ChannelJson(1, 5, GuildId, "announce")},{FakeDiscordHandler.ChannelJson(2, 13, GuildId, "stage1")},{FakeDiscordHandler.ForumJson(3, "forum1")},{FakeDiscordHandler.ChannelJson(4, 16, GuildId, "media1")},{Category()}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        foreach (var (type, expected) in new[] { ("announcement", "NEWS channel: announce"), ("news", "NEWS channel: announce"), ("stage", "STAGE channel: stage1"), ("forum", "FORUM channel: forum1"), ("media", "MEDIA channel: media1"), ("category", "CATEGORY channel: Info") })
        {
            var (isError, text) = await CallAsync(server, "list_channels", ("type", type));
            Assert.False(isError, text);
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }

        var thread = await CallAsync(server, "list_channels", ("type", "thread"));
        Assert.Equal("No channels match.", thread.Text);
    }

    [Fact]
    public async Task Get_channel_shows_a_voice_channels_bitrate_and_a_stage_with_and_without_a_live_event()
    {
        const ulong stage = 555000000000000013;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/555000000000000002", Voice())
            .On(HttpMethod.Get, $"/channels/{stage}", FakeDiscordHandler.ChannelJson(stage, 13, GuildId, "Stage"))
            .On(HttpMethod.Get, $"/stage-instances/{stage}", FakeDiscordHandler.Error(10006, "Unknown Stage Instance"), HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var voice = await CallAsync(server, "get_channel", ("channelId", "555000000000000002"));
        var none = await CallAsync(server, "get_channel", ("channelId", stage.ToString()));

        Assert.Contains("Bitrate: 64000", voice.Text, StringComparison.Ordinal);
        Assert.Contains("No live stage.", none.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_says_so_when_a_threads_members_cannot_be_listed()
    {
        const ulong thread = 555000000000000044;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{thread}", FakeDiscordHandler.ThreadJson(thread, ChannelId, "idea"))
            .On(HttpMethod.Get, $"/channels/{thread}/thread-members", FakeDiscordHandler.Error(50001, "Missing Access"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", thread.ToString()));

        Assert.False(isError, text);
        Assert.Contains("(Thread members could not be listed. Listing them needs the Server Members intent.)", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("recent_activity", "list_view", 0, 1)]
    [InlineData("latest_activity", "gallery_view", 0, 2)]
    [InlineData("creation_time", "list_view", 1, 1)]
    [InlineData("creation_date", "list_view", 1, 1)]
    public async Task A_forums_default_sort_and_layout_are_sent_with_their_discord_numbers(string sort, string layout, int sortNumber, int layoutNumber)
    {
        const ulong forum = 555000000000000077;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{forum}", FakeDiscordHandler.ForumJson(forum, "ideas"))
            .On(HttpMethod.Patch, $"/channels/{forum}", FakeDiscordHandler.ForumJson(forum, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", forum.ToString()), ("defaultSort", sort), ("defaultLayout", layout));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal(sortNumber, body.GetProperty("default_sort_order").GetInt32());
        Assert.Equal(layoutNumber, body.GetProperty("default_forum_layout").GetInt32());
    }

    [Fact]
    public async Task Tags_cannot_be_set_on_a_thread_whose_parent_is_not_a_forum()
    {
        const ulong thread = 555000000000000044;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{thread}", FakeDiscordHandler.ThreadJson(thread, ChannelId, "idea"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", thread.ToString()), ("tagIds", FakeDiscordHandler.BugTag.ToString()));

        Assert.True(isError);
        Assert.Contains("is not a forum post, so it has no tags", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tools_refuse_a_channel_that_belongs_to_another_server()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel(guild: OtherGuild));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("was not found in server", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Editing_with_an_empty_category_sends_an_explicit_null_parent()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel(parent: CategoryId))
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", TextChannel(name: "renamed"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("name", "renamed"), ("categoryId", ""), ("reason", "tidy up"));

        Assert.False(isError, text);
        Assert.Contains("Updated text channel: renamed", text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.Equal("renamed", body.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("parent_id").ValueKind);
    }

    [Fact]
    public async Task Editing_without_any_change_is_rejected_before_calling_discord()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("Nothing to change", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task The_type_of_an_existing_channel_cannot_be_changed()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("type", "voice"));

        Assert.True(isError);
        Assert.Contains("type cannot be changed", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("bitrate", 64000)]
    [InlineData("archived", true)]
    [InlineData("defaultSort", "CREATION_TIME")]
    public async Task Fields_that_do_not_exist_on_this_kind_of_channel_are_refused(string field, object value)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), (field, value));

        Assert.True(isError);
        Assert.Contains("only apply to", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task Editing_moves_a_channel_into_a_category_after_checking_it_is_one()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Get, $"/channels/{CategoryId}", Category())
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", TextChannel(parent: CategoryId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("categoryId", CategoryId.ToString()), ("position", 0));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal(CategoryId.ToString(), body.GetProperty("parent_id").ToString());
        Assert.Equal(0, body.GetProperty("position").GetInt32());
    }

    [Fact]
    public async Task Editing_rejects_a_target_category_that_is_not_a_category()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Get, $"/channels/{CategoryId}", TextChannel(CategoryId, "not-a-category"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("categoryId", CategoryId.ToString()));

        Assert.True(isError);
        Assert.Contains("is not a category", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task Editing_a_category_renames_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{CategoryId}", Category())
            .On(HttpMethod.Patch, $"/channels/{CategoryId}", Category(name: "Renamed"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", CategoryId.ToString()), ("name", "Renamed"));

        Assert.False(isError, text);
        Assert.Contains("Updated category channel: Renamed", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Editing_a_voice_channel_sends_the_voice_fields_and_an_automatic_region_as_null()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", Voice(ChannelId))
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", Voice(ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("bitrate", 96000), ("userLimit", 0), ("rtcRegion", ""));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal(96000, body.GetProperty("bitrate").GetInt32());
        Assert.Equal(0, body.GetProperty("user_limit").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("rtc_region").ValueKind);
    }

    [Fact]
    public async Task A_voice_status_is_set_on_its_own_without_patching_the_channel()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", Voice(ChannelId))
            .On(HttpMethod.Put, $"/channels/{ChannelId}/voice-status", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("voiceStatus", "Movie night"));

        Assert.False(isError, text);
        Assert.Contains($"Updated voice channel: Lounge (ID: {ChannelId})", text, StringComparison.Ordinal);
        Assert.Equal("Movie night", Body(discord, "PUT").GetProperty("status").GetString());
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task A_voice_status_goes_with_the_other_edits_and_an_empty_one_clears_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", Voice(ChannelId))
            .On(HttpMethod.Put, $"/channels/{ChannelId}/voice-status", string.Empty, HttpStatusCode.NoContent)
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", Voice(ChannelId, "Cinema"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("voiceStatus", ""), ("name", "Cinema"));

        Assert.False(isError, text);
        Assert.Contains("Cinema", text, StringComparison.Ordinal);
        Assert.Equal(string.Empty, Body(discord, "PUT").GetProperty("status").GetString());
        Assert.Equal("Cinema", Body(discord, "PATCH").GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_voice_status_is_refused_on_a_text_channel_when_creating_and_when_too_long()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (onText, textError) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("voiceStatus", "hi"));
        var (onCreate, createError) = await CallAsync(server, "save_channel", ("name", "x"), ("type", "voice"), ("voiceStatus", "hi"));
        var (tooLong, longError) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("voiceStatus", new string('x', 501)));

        Assert.True(onText);
        Assert.Contains("is not a voice channel", textError, StringComparison.Ordinal);
        Assert.True(onCreate);
        Assert.Contains("existing voice channel", createError, StringComparison.Ordinal);
        Assert.True(tooLong);
        Assert.Contains("at most 500 characters", longError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_channel_deletes_after_checking_the_server()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Delete, $"/channels/{ChannelId}", TextChannel());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_channel", ("channelId", ChannelId.ToString()), ("reason", "cleanup"));

        Assert.False(isError, text);
        Assert.Contains("Deleted TEXT channel: general", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Delete_channel_deletes_a_category()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{CategoryId}", Category())
            .On(HttpMethod.Delete, $"/channels/{CategoryId}", Category());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_channel", ("channelId", CategoryId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Deleted category: Info", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_channel_refuses_a_channel_of_another_server()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel(guild: OtherGuild));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, _) = await CallAsync(server, "delete_channel", ("channelId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Reorder_sends_every_move_in_one_call()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{Category()},{TextChannel(1, "a")},{TextChannel(2, "b")}]")
            .On(HttpMethod.Patch, $"/guilds/{GuildId}/channels", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "reorder_channels", ("moves", new[]
        {
            new Dictionary<string, object?> { ["channelId"] = "1", ["position"] = 0, ["parentId"] = CategoryId.ToString() },
            new Dictionary<string, object?> { ["channelId"] = "2", ["position"] = 1, ["lockPermissions"] = true },
        }));

        Assert.False(isError, text);
        Assert.Equal("Moved 2 channels.", text);
        var body = Body(discord, "PATCH");
        Assert.Equal(2, body.GetArrayLength());
        Assert.Equal(CategoryId.ToString(), body[0].GetProperty("parent_id").ToString());
        Assert.True(body[1].GetProperty("lock_permissions").GetBoolean());
    }

    [Fact]
    public async Task Reorder_checks_its_input_and_the_channels_before_changing_anything()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{TextChannel(1, "a")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var empty = await CallAsync(server, "reorder_channels", ("moves", Array.Empty<object>()));
        var nothing = await CallAsync(server, "reorder_channels", ("moves", new[] { new Dictionary<string, object?> { ["channelId"] = "1" } }));
        var unknown = await CallAsync(server, "reorder_channels", ("moves", new[] { new Dictionary<string, object?> { ["channelId"] = "99", ["position"] = 0 } }));

        Assert.Contains("1 to 100 channels", empty.Text, StringComparison.Ordinal);
        Assert.Contains("needs a position, a parentId or both", nothing.Text, StringComparison.Ordinal);
        Assert.Contains("Channel 99 was not found", unknown.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task Get_channel_names_roles_and_shows_allow_and_deny()
    {
        var discord = WithRoles().On(HttpMethod.Get, $"/channels/{ChannelId}", ChannelWithOverwrites());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Permission overwrites (2):", text, StringComparison.Ordinal);
        Assert.Contains($"Role Mods (ID: {RoleId})", text, StringComparison.Ordinal);
        Assert.Contains("Allow: View Channels (1024)", text, StringComparison.Ordinal);
        Assert.Contains("Deny: Send Messages (2048)", text, StringComparison.Ordinal);
        Assert.Contains($"Member (ID: {UserId})", text, StringComparison.Ordinal);
        Assert.Contains("Deny: Add Reactions (64)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_shows_no_overwrite_section_for_a_channel_without_any()
    {
        var discord = WithRoles().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (_, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.DoesNotContain("Permission overwrites", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_on_a_thread_reports_state_counts_link_and_members()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans", archived: true, locked: true))
            .OnPath(HttpMethod.Get, p => p.StartsWith($"/channels/{ThreadId}/thread-members", StringComparison.Ordinal),
                $$"""[{"id":"{{ThreadId}}","user_id":"{{UserId}}","join_timestamp":"2026-12-14T12:00:00.000000+00:00","flags":0}]""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ThreadId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Type: THREAD", text, StringComparison.Ordinal);
        Assert.Contains("Archived: True", text, StringComparison.Ordinal);
        Assert.Contains("Locked: True", text, StringComparison.Ordinal);
        Assert.Contains("Messages: 3", text, StringComparison.Ordinal);
        Assert.Contains($"Parent channel ID: {ChannelId}", text, StringComparison.Ordinal);
        Assert.Contains($"Jump URL: https://discord.com/channels/{GuildId}/{ThreadId}", text, StringComparison.Ordinal);
        Assert.Contains($"Thread members (1): {UserId}", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_on_a_forum_lists_its_tags()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ForumId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Type: FORUM", text, StringComparison.Ordinal);
        Assert.Contains("Topic: Be kind", text, StringComparison.Ordinal);
        Assert.Contains("Tags (1):", text, StringComparison.Ordinal);
        Assert.Contains($"- Bug (ID: {FakeDiscordHandler.BugTag})", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Creating_a_forum_sends_topic_slowmode_sort_and_layout()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/channels", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel",
            ("name", "ideas"), ("type", "forum"), ("topic", "Be kind"), ("slowmode", 30), ("defaultSort", "CREATION_TIME"), ("defaultLayout", "GALLERY_VIEW"));

        Assert.False(isError, text);
        Assert.Contains("Created forum channel: ideas", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal(15, body.GetProperty("type").GetInt32());
        Assert.Equal(30, body.GetProperty("rate_limit_per_user").GetInt32());
        Assert.Equal(1, body.GetProperty("default_sort_order").GetInt32());
        Assert.Equal(2, body.GetProperty("default_forum_layout").GetInt32());
    }

    [Fact]
    public async Task Editing_a_forum_sends_sort_layout_and_clears_the_category()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Patch, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_channel", ("channelId", ForumId.ToString()), ("defaultSort", "CREATION_TIME"), ("defaultLayout", "GALLERY_VIEW"), ("categoryId", ""));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal(1, body.GetProperty("default_sort_order").GetInt32());
        Assert.Equal(2, body.GetProperty("default_forum_layout").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("parent_id").ValueKind);
    }

    [Fact]
    public async Task Unknown_sort_and_layout_values_are_rejected()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var sort = await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("defaultSort", "BEST"));
        var layout = await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("defaultLayout", "GRID"));

        Assert.Contains("defaultSort must be", sort.Text, StringComparison.Ordinal);
        Assert.Contains("defaultLayout must be", layout.Text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Editing_a_forum_post_locks_pins_and_sets_tags_in_one_call()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ForumId, "Dark mode"))
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Patch, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ForumId, "Dark mode", locked: true, flags: 2));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_channel",
            ("channelId", ThreadId.ToString()), ("locked", true), ("pinned", true), ("tagIds", FakeDiscordHandler.BugTag.ToString()));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.True(body.GetProperty("locked").GetBoolean());
        Assert.Equal(2, body.GetProperty("flags").GetInt32());
        Assert.Equal(FakeDiscordHandler.BugTag.ToString(), body.GetProperty("applied_tags")[0].ToString());
        Assert.False(body.TryGetProperty("archived", out _));
    }

    [Fact]
    public async Task Unpinning_keeps_the_other_flags()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ForumId, "Dark mode", flags: 2 | 16))
            .On(HttpMethod.Patch, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ForumId, "Dark mode"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ThreadId.ToString()), ("pinned", false));

        Assert.False(isError, text);
        Assert.Equal(16, Body(discord, "PATCH").GetProperty("flags").GetInt32());
    }

    [Fact]
    public async Task Archiving_a_thread_sends_archived_and_refuses_category_fields()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans"))
            .On(HttpMethod.Patch, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans", archived: true));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var archive = await CallAsync(server, "save_channel", ("channelId", ThreadId.ToString()), ("archived", true));
        var move = await CallAsync(server, "save_channel", ("channelId", ThreadId.ToString()), ("position", 1));

        Assert.False(archive.IsError, archive.Text);
        Assert.True(Body(discord, "PATCH").GetProperty("archived").GetBoolean());
        Assert.True(move.IsError);
        Assert.Contains("do not apply", move.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_on_a_stage_channel_shows_the_live_stage()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{StageId}", FakeDiscordHandler.ChannelJson(StageId, 13, GuildId, "Stage"))
            .On(HttpMethod.Get, $"/stage-instances/{StageId}", StageInstance());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", StageId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Live stage: Town hall", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_text_type_filter_lists_text_channels()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general")}]");
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var channels = await CallAsync(server, "list_channels", ("type", "text"));

        Assert.Contains("general", channels.Text, StringComparison.Ordinal);
    }

    // ---- forum, voice and thread options

    [Fact]
    public async Task A_forums_defaults_are_sent_with_their_discord_names()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Patch, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_channel", ("channelId", ForumId.ToString()),
            ("defaultReactionEmoji", "\U0001F44D"), ("defaultThreadSlowmode", 30), ("defaultAutoArchiveDuration", 4320), ("defaultTagSetting", "any"), ("requireTag", true));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal("\U0001F44D", body.GetProperty("default_reaction_emoji").GetProperty("emoji_name").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("default_reaction_emoji").GetProperty("emoji_id").ValueKind);
        Assert.Equal(30, body.GetProperty("default_thread_rate_limit_per_user").GetInt32());
        Assert.Equal(4320, body.GetProperty("default_auto_archive_duration").GetInt32());
        Assert.Equal("match_some", body.GetProperty("default_tag_setting").GetString());
        Assert.Equal(16, body.GetProperty("flags").GetInt32());
    }

    [Fact]
    public async Task A_custom_default_reaction_emoji_is_sent_by_id_and_an_empty_one_clears_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Patch, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("defaultReactionEmoji", "blob:999000000000000001"));
        var custom = Body(discord, "PATCH").GetProperty("default_reaction_emoji");
        await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("defaultReactionEmoji", ""), ("defaultTagSetting", ""));
        var cleared = Body(discord, "PATCH");

        Assert.Equal("999000000000000001", custom.GetProperty("emoji_id").GetString());
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("default_reaction_emoji").ValueKind);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("default_tag_setting").ValueKind);
    }

    [Fact]
    public async Task Requiring_a_tag_keeps_the_forums_other_flags()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas").Replace("\"flags\":0", "\"flags\":2", StringComparison.Ordinal))
            .On(HttpMethod.Patch, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("requireTag", true));

        Assert.False(isError, text);
        Assert.Equal(18, Body(discord, "PATCH").GetProperty("flags").GetInt32());
    }

    [Fact]
    public async Task Forum_tags_are_merged_with_the_ones_it_has_so_none_is_lost()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Patch, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_channel", ("channelId", ForumId.ToString()),
            ("availableTags", new object[] { new { name = "Idea", emoji = "\U0001F4A1" }, new { id = FakeDiscordHandler.BugTag.ToString(), moderated = true } }));

        Assert.False(isError, text);
        var tags = Body(discord, "PATCH").GetProperty("available_tags").EnumerateArray().ToList();
        Assert.Equal(2, tags.Count);
        Assert.Equal("Bug", tags[0].GetProperty("name").GetString());
        Assert.True(tags[0].GetProperty("moderated").GetBoolean());
        Assert.Equal(FakeDiscordHandler.BugTag.ToString(), tags[0].GetProperty("id").GetString());
        Assert.Equal("Idea", tags[1].GetProperty("name").GetString());
        Assert.Equal("\U0001F4A1", tags[1].GetProperty("emoji_name").GetString());
        Assert.False(tags[1].TryGetProperty("id", out _));
    }

    [Fact]
    public async Task A_forum_tag_can_be_deleted_and_an_unknown_one_is_refused()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Patch, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var removed = await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("availableTags", new object[] { new { id = FakeDiscordHandler.BugTag.ToString(), delete = true } }));
        var tags = Body(discord, "PATCH").GetProperty("available_tags").GetArrayLength();
        var patches = discord.Requests.Count(r => r.Method == HttpMethod.Patch);
        var unknown = await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("availableTags", new object[] { new { id = "123", name = "x" } }));

        Assert.False(removed.IsError, removed.Text);
        Assert.Equal(0, tags);
        Assert.True(unknown.IsError);
        Assert.Contains("has no tag", unknown.Text, StringComparison.Ordinal);
        Assert.Equal(patches, discord.Requests.Count(r => r.Method == HttpMethod.Patch));
    }

    [Theory]
    [MemberData(nameof(BadTags))]
    public async Task Bad_forum_tags_are_refused_before_anything_is_sent(object tags, string message)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("availableTags", tags));

        Assert.True(isError);
        Assert.Contains(message, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    public static TheoryData<object, string> BadTags() => new()
    {
        { Array.Empty<object>(), "availableTags is empty" },
        { new object[] { new { moderated = true } }, "needs a name" },
        { new object[] { new { name = "an extremely long tag name here" } }, "1 to 20 characters" },
        { new object[] { new { name = "x", delete = true } }, "give its id" },
    };

    [Fact]
    public async Task A_forum_cannot_have_more_than_twenty_tags()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ForumId.ToString()), ("availableTags", Enumerable.Range(0, 20).Select(i => (object)new { name = $"t{i}" }).ToArray()));

        Assert.True(isError);
        Assert.Contains("at most 20 tags", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task A_voice_channels_video_quality_is_sent_and_a_text_channel_refuses_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", Voice(ChannelId))
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", Voice(ChannelId));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("videoQualityMode", "full"));
        var bad = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("videoQualityMode", "ultra"));

        Assert.False(isError, text);
        Assert.Equal(2, Body(discord, "PATCH").GetProperty("video_quality_mode").GetInt32());
        Assert.True(bad.IsError);
    }

    [Theory]
    [InlineData("videoQualityMode", "auto")]
    [InlineData("defaultReactionEmoji", "\U0001F44D")]
    [InlineData("defaultTagSetting", "all")]
    [InlineData("invitable", true)]
    [InlineData("autoArchiveDuration", 60)]
    [InlineData("requireTag", true)]
    public async Task The_new_options_are_refused_on_a_channel_they_do_not_fit(string field, object value)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), (field, value));

        Assert.True(isError);
        Assert.Contains("only appl", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task A_text_channels_default_thread_settings_are_sent()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", TextChannel())
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", TextChannel());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("defaultAutoArchiveDuration", 60), ("defaultThreadSlowmode", 5));

        Assert.False(isError, text);
        var body = Body(discord, "PATCH");
        Assert.Equal(60, body.GetProperty("default_auto_archive_duration").GetInt32());
        Assert.Equal(5, body.GetProperty("default_thread_rate_limit_per_user").GetInt32());
    }

    [Fact]
    public async Task A_threads_auto_archive_time_is_sent_and_invitable_needs_a_private_thread()
    {
        const ulong thread = 555000000000000044;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{thread}", FakeDiscordHandler.ThreadJson(thread, ChannelId, "chat"))
            .On(HttpMethod.Patch, $"/channels/{thread}", FakeDiscordHandler.ThreadJson(thread, ChannelId, "chat"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var ok = await CallAsync(server, "save_channel", ("channelId", thread.ToString()), ("autoArchiveDuration", 10080));
        var invitable = await CallAsync(server, "save_channel", ("channelId", thread.ToString()), ("invitable", false));

        Assert.False(ok.IsError, ok.Text);
        Assert.Equal(10080, Body(discord, "PATCH").GetProperty("auto_archive_duration").GetInt32());
        Assert.True(invitable.IsError);
        Assert.Contains("private thread", invitable.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("defaultAutoArchiveDuration", 90)]
    [InlineData("autoArchiveDuration", 0)]
    [InlineData("defaultThreadSlowmode", 30000)]
    public async Task Out_of_range_archive_times_and_slowmodes_are_refused(string field, int value)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, _) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), (field, value));

        Assert.True(isError);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_new_forum_is_created_with_its_defaults_and_tags()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/channels", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_channel", ("name", "ideas"), ("type", "forum"),
            ("defaultReactionEmoji", "\U0001F44D"), ("defaultThreadSlowmode", 10), ("defaultAutoArchiveDuration", 1440),
            ("availableTags", new object[] { new { name = "Bug", moderated = true }, new { name = "Idea" } }));

        Assert.False(isError, text);
        var body = Body(discord, "POST");
        Assert.Equal("\U0001F44D", body.GetProperty("default_reaction_emoji").GetProperty("emoji_name").GetString());
        Assert.Equal(10, body.GetProperty("default_thread_rate_limit_per_user").GetInt32());
        Assert.Equal(1440, body.GetProperty("default_auto_archive_duration").GetInt32());
        Assert.Equal(["Bug", "Idea"], body.GetProperty("available_tags").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
    }

    [Theory]
    [InlineData("requireTag", true)]
    [InlineData("defaultTagSetting", "all")]
    [InlineData("invitable", true)]
    [InlineData("autoArchiveDuration", 60)]
    public async Task Options_that_need_an_existing_channel_are_refused_when_creating(string field, object value)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, _) = await CallAsync(server, "save_channel", ("name", "ideas"), ("type", "forum"), (field, value));

        Assert.True(isError);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Get_channel_shows_a_forums_defaults_and_whether_a_tag_is_required()
    {
        var forum = FakeDiscordHandler.ForumJson(ChannelId, "ideas")
            .Replace("\"flags\":0", "\"flags\":16", StringComparison.Ordinal)
            .Replace("\"default_sort_order\":0", "\"default_sort_order\":0,\"default_reaction_emoji\":{\"emoji_id\":\"800000000000000099\",\"emoji_name\":\"party_blob\"},\"default_thread_rate_limit_per_user\":30", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", forum);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Default reaction emoji: party_blob:800000000000000099", text, StringComparison.Ordinal);
        Assert.Contains("Default thread slowmode: 30s", text, StringComparison.Ordinal);
        Assert.Contains("Post needs a tag: yes", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_shows_a_unicode_default_emoji_and_none_when_a_forum_has_no_default()
    {
        var unicode = FakeDiscordHandler.ForumJson(ChannelId, "ideas")
            .Replace("\"default_sort_order\":0", "\"default_sort_order\":0,\"default_reaction_emoji\":{\"emoji_id\":null,\"emoji_name\":\"🦊\"}", StringComparison.Ordinal);
        var plain = FakeDiscordHandler.ForumJson(ChannelId + 1, "plain");
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", unicode)
            .On(HttpMethod.Get, $"/channels/{ChannelId + 1}", plain);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var withEmoji = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));
        var without = await CallAsync(server, "get_channel", ("channelId", (ChannelId + 1).ToString()));

        Assert.Contains("Default reaction emoji: 🦊", withEmoji.Text, StringComparison.Ordinal);
        Assert.Contains("Default reaction emoji: none", without.Text, StringComparison.Ordinal);
        Assert.Contains("Post needs a tag: no", without.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_channel_shows_the_tags_on_a_forum_post_and_a_voice_channels_video_quality()
    {
        const ulong post = 555000000000000055;
        const ulong voice = 555000000000000056;
        var tagged = FakeDiscordHandler.ThreadJson(post, ChannelId, "post").Replace("\"flags\":0", "\"flags\":0,\"applied_tags\":[\"888000000000000001\"]", StringComparison.Ordinal);
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{post}", tagged)
            .On(HttpMethod.Get, $"/channels/{post}/thread-members", "[]")
            .On(HttpMethod.Get, $"/channels/{voice}", FakeDiscordHandler.ChannelJson(voice, 2, GuildId, "voice"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var thread = await CallAsync(server, "get_channel", ("channelId", post.ToString()));
        var channel = await CallAsync(server, "get_channel", ("channelId", voice.ToString()));

        Assert.Contains("Tags: 888000000000000001", thread.Text, StringComparison.Ordinal);
        Assert.Contains("Video quality:", channel.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stage_channel_takes_the_voice_settings_and_shows_them()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 13, GuildId, "Town hall"))
            .On(HttpMethod.Get, $"/stage-instances/{ChannelId}", FakeDiscordHandler.Error(10006, "Unknown Stage Instance"), HttpStatusCode.NotFound)
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", """{"name":"Town hall"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var edited = await CallAsync(
            server, "save_channel", ("channelId", ChannelId.ToString()), ("bitrate", 64000), ("userLimit", 500), ("rtcRegion", "rotterdam"), ("videoQualityMode", "full"));
        var shown = await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        Assert.False(edited.IsError, edited.Text);
        var body = Body(discord, "PATCH");
        Assert.Equal(64000, body.GetProperty("bitrate").GetInt32());
        Assert.Equal(500, body.GetProperty("user_limit").GetInt32());
        Assert.Equal("rotterdam", body.GetProperty("rtc_region").GetString());
        Assert.Equal(2, body.GetProperty("video_quality_mode").GetInt32());
        Assert.Contains("Type: STAGE", shown.Text, StringComparison.Ordinal);
        Assert.Contains("Bitrate: 64000\nUser Limit: 0\nVideo quality: ", shown.Text, StringComparison.Ordinal);
        Assert.Contains("Slowmode: 0s", shown.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Default auto-archive", shown.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("stage", 99, null)]
    [InlineData("stage", 100, "between 0 and 99")]
    [InlineData("stage", 10000, "only a stage channel that is there already takes up to 10000")]
    [InlineData("voice", 100, "between 0 and 99")]
    public async Task The_highest_user_limit_depends_on_the_kind_of_new_channel(string type, int limit, string? refusal)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/channels", Voice());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("name", "Lounge"), ("type", type), ("userLimit", limit));

        Assert.Equal(refusal is not null, isError);
        Assert.Contains(refusal ?? "Created", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_voice_channel_cannot_be_given_a_stage_sized_user_limit()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 2, GuildId, "Lounge"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("userLimit", 100));

        Assert.True(isError);
        Assert.Contains("between 0 and 99", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }
}
