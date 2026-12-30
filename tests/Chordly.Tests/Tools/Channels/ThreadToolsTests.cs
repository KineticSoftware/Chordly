using System.Net;
using System.Text.Json.Nodes;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Channels;

/// <summary>Threads, forum channels and posts, thread members, announcement following and stages.</summary>
public class ThreadToolsTests
{
    private const ulong ThreadId = 800000000000000002;

    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong ForumId = 800000000000000001;

    private const ulong TextParentId = 700000000000000001;

    private const ulong UserId = 222222222222222222;

    private const ulong StageId = 900000000000000001;

    private static string ActiveThreads(params string[] threads) => $$$"""{"threads":[{{{string.Join(",", threads)}}}],"members":[]}""";

    private static string PostWithMessage()
        => FakeDiscordHandler.ThreadJson(ThreadId, ForumId, "Dark mode").TrimEnd()[..^1] + ",\"message\":" + FakeDiscordHandler.MessageJson(ThreadId, ThreadId, "Please add it") + "}";

    private static string StageInstance(string topic = "Town hall")
        => $$"""{"id":"900000000000000009","guild_id":"{{GuildId}}","channel_id":"{{StageId}}","topic":"{{topic}}","privacy_level":2,"discoverable_disabled":false}""";

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    [Fact]
    public async Task List_threads_defaults_to_the_servers_active_threads_and_names_the_parent()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/threads/active", ActiveThreads(FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans")))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", $"[{FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general")}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_threads");

        Assert.False(isError, text);
        Assert.Contains("Retrieved 1 active threads in the server", text, StringComparison.Ordinal);
        Assert.Contains("**Plans**", text, StringComparison.Ordinal);
        Assert.Contains("• Channel: #general", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_threads_of_one_channel_leaves_out_other_channels_threads()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Get, $"/guilds/{GuildId}/threads/active", ActiveThreads(
                FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans"), FakeDiscordHandler.ThreadJson(ThreadId + 5, ForumId, "Elsewhere")));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_threads", ("channelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Retrieved 1 active threads in #general", text, StringComparison.Ordinal);
        Assert.Contains($"https://discord.com/channels/{GuildId}/{ThreadId}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Elsewhere", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("archived", "/threads/archived/public")]
    [InlineData("private", "/threads/archived/private")]
    public async Task List_threads_reads_the_archive_that_was_asked_for(string status, string path)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .OnPath(HttpMethod.Get, p => p.StartsWith($"/channels/{ChannelId}{path}", StringComparison.Ordinal),
                $$$"""{"threads":[{{{FakeDiscordHandler.ThreadJson(ThreadId + 1, ChannelId, "Old plans", archived: true)}}}],"members":[],"has_more":false}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_threads", ("channelId", ChannelId.ToString()), ("status", status));

        Assert.False(isError, text);
        Assert.Contains($"Retrieved 1 {status} threads in #general", text, StringComparison.Ordinal);
        Assert.Contains("**Old plans**", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_threads_checks_status_and_channel_arguments()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 2, GuildId, "Lounge"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var badStatus = await CallAsync(server, "list_threads", ("status", "old"));
        var needsChannel = await CallAsync(server, "list_threads", ("status", "archived"));
        var voice = await CallAsync(server, "list_threads", ("channelId", ChannelId.ToString()));

        Assert.Contains("status must be", badStatus.Text, StringComparison.Ordinal);
        Assert.Contains("channelId is required to list archived threads", needsChannel.Text, StringComparison.Ordinal);
        Assert.Contains("cannot contain threads", voice.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forum_post_is_created_with_its_first_message_and_a_known_tag()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Post, $"/channels/{ForumId}/threads", PostWithMessage());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "create_thread",
            ("channelId", ForumId.ToString()), ("name", "Dark mode"), ("content", "Please add it"), ("tagIds", FakeDiscordHandler.BugTag.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Created forum post: **Dark mode** (ID: {ThreadId})", text, StringComparison.Ordinal);
        var post = Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post);
        Assert.Contains("Please add it", post.Body, StringComparison.Ordinal);
        Assert.Contains(FakeDiscordHandler.BugTag.ToString(), post.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forum_post_with_an_unknown_tag_or_no_content_is_refused_before_posting()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var tag = await CallAsync(server, "create_thread", ("channelId", ForumId.ToString()), ("name", "t"), ("content", "m"), ("tagIds", "123456789012345678"));
        var empty = await CallAsync(server, "create_thread", ("channelId", ForumId.ToString()), ("name", "t"));

        Assert.Contains("Unknown tag", tag.Text, StringComparison.Ordinal);
        Assert.Contains("content is required", empty.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task A_thread_title_over_100_characters_is_rejected()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_thread", ("channelId", ForumId.ToString()), ("name", new string('t', 101)), ("content", "m"));

        Assert.True(isError);
        Assert.Contains("at most 100", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_standalone_thread_is_public_by_default_and_can_be_private()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Post, $"/channels/{ChannelId}/threads", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var open = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "Plans"));
        var closed = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "Plans"), ("visibility", "private"), ("invitable", false), ("autoArchiveMinutes", 60));

        Assert.False(open.IsError, open.Text);
        Assert.False(closed.IsError, closed.Text);
        Assert.Contains($"Created thread: **Plans** (ID: {ThreadId})", open.Text, StringComparison.Ordinal);
        var posts = discord.Requests.Where(r => r.Method == HttpMethod.Post).Select(r => JsonElement.Parse(r.Body!)).ToList();
        Assert.Equal(11, posts[0].GetProperty("type").GetInt32());
        Assert.Equal(12, posts[1].GetProperty("type").GetInt32());
        Assert.False(posts[1].GetProperty("invitable").GetBoolean());
        Assert.Equal(60, posts[1].GetProperty("auto_archive_duration").GetInt32());
    }

    [Fact]
    public async Task A_standalone_thread_in_an_announcement_channel_has_the_type_of_its_own_and_cannot_be_private()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 5, GuildId, "news"))
            .On(HttpMethod.Post, $"/channels/{ChannelId}/threads", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var open = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "Plans"));
        var closed = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "Plans"), ("visibility", "private"));

        Assert.False(open.IsError, open.Text);
        Assert.True(closed.IsError);
        Assert.Contains("An announcement channel has no private threads", closed.Text, StringComparison.Ordinal);
        var post = Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal(10, JsonElement.Parse(post.Body!).GetProperty("type").GetInt32());
    }

    [Fact]
    public async Task A_thread_can_start_from_a_message()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Post, $"/channels/{ChannelId}/messages/777/threads", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "About that"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "About that"), ("messageId", "777"));

        Assert.False(isError, text);
        Assert.Contains("About that", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("visibility", "secret", "visibility must be")]
    [InlineData("autoArchiveMinutes", 5, "autoArchiveMinutes must be")]
    public async Task Thread_options_are_checked_before_calling_discord(string field, object value, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "x"), (field, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Threads_cannot_start_in_a_voice_channel_or_carry_forum_fields_in_a_text_channel()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 2, GuildId, "Lounge"))
            .On(HttpMethod.Get, $"/channels/{TextParentId}", FakeDiscordHandler.ChannelJson(TextParentId, 0, GuildId, "general"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var voice = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "x"));
        var withContent = await CallAsync(server, "create_thread", ("channelId", TextParentId.ToString()), ("name", "x"), ("content", "hi"));

        Assert.Contains("cannot contain threads", voice.Text, StringComparison.Ordinal);
        Assert.Contains("only apply to a forum", withContent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task The_bot_joins_and_leaves_a_thread_when_no_user_is_given()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans"))
            .On(HttpMethod.Put, $"/channels/{ThreadId}/thread-members/@me", string.Empty, HttpStatusCode.NoContent)
            .On(HttpMethod.Delete, $"/channels/{ThreadId}/thread-members/@me", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var join = await CallAsync(server, "add_thread_member", ("threadId", ThreadId.ToString()));
        var leave = await CallAsync(server, "remove_thread_member", ("threadId", ThreadId.ToString()));

        Assert.Contains("The bot joined thread", join.Text, StringComparison.Ordinal);
        Assert.Contains("The bot left thread", leave.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_named_user_is_added_to_and_removed_from_a_thread()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ThreadId}", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans"))
            .On(HttpMethod.Put, $"/channels/{ThreadId}/thread-members/{UserId}", string.Empty, HttpStatusCode.NoContent)
            .On(HttpMethod.Delete, $"/channels/{ThreadId}/thread-members/{UserId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var add = await CallAsync(server, "add_thread_member", ("threadId", ThreadId.ToString()), ("userId", UserId.ToString()));
        var remove = await CallAsync(server, "remove_thread_member", ("threadId", ThreadId.ToString()), ("userId", UserId.ToString()));

        Assert.False(add.IsError, add.Text);
        Assert.False(remove.IsError, remove.Text);
        Assert.Contains($"Added user {UserId}", add.Text, StringComparison.Ordinal);
        Assert.Contains($"Removed user {UserId}", remove.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Thread_member_tools_refuse_a_channel_that_is_not_a_thread()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "add_thread_member", ("threadId", ChannelId.ToString()));

        Assert.True(isError);
        Assert.Contains("is not a thread", text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Following_an_announcement_channel_posts_to_the_source_with_the_target()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "feed"))
            .On(HttpMethod.Post, "/channels/123456789012345678/followers", $$"""{"channel_id":"123456789012345678","webhook_id":"{{UserId}}"}""");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "follow_announcement_channel", ("channelId", "123456789012345678"), ("targetChannelId", ChannelId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"webhook ID: {UserId}", text, StringComparison.Ordinal);
        Assert.Contains(ChannelId.ToString(), Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stage_is_started_when_none_is_live_and_edited_when_one_is()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{StageId}", FakeDiscordHandler.ChannelJson(StageId, 13, GuildId, "Stage"))
            .On(HttpMethod.Post, "/stage-instances", StageInstance())
            .On(HttpMethod.Get, $"/stage-instances/{StageId}", FakeDiscordHandler.Error(10067, "Unknown Stage Instance"), HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var start = await CallAsync(server, "set_stage_instance", ("channelId", StageId.ToString()), ("topic", "Town hall"));

        Assert.False(start.IsError, start.Text);
        Assert.Contains("Started the stage", start.Text, StringComparison.Ordinal);
        Assert.Contains("Town hall", Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post).Body, StringComparison.Ordinal);

        discord.On(HttpMethod.Get, $"/stage-instances/{StageId}", StageInstance())
            .On(HttpMethod.Patch, $"/stage-instances/{StageId}", StageInstance("Q and A"));
        var edit = await CallAsync(server, "set_stage_instance", ("channelId", StageId.ToString()), ("topic", "Q and A"), ("privacy", "public"));

        Assert.False(edit.IsError, edit.Text);
        Assert.Contains("Updated the stage", edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forum_post_cannot_start_from_a_message()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_thread", ("channelId", ForumId.ToString()), ("name", "t"), ("content", "m"), ("messageId", "777"));

        Assert.True(isError);
        Assert.Contains("messageId only applies to text and announcement channels", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(4320)]
    [InlineData(10080)]
    public async Task A_thread_can_archive_after_a_day_three_days_or_a_week(int minutes)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Post, $"/channels/{ChannelId}/threads", FakeDiscordHandler.ThreadJson(ThreadId, ChannelId, "Plans"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "create_thread", ("channelId", ChannelId.ToString()), ("name", "Plans"), ("autoArchiveMinutes", minutes));

        Assert.False(isError, text);
        Assert.Equal(minutes, Body(discord, "POST").GetProperty("auto_archive_duration").GetInt32());
    }

    [Fact]
    public async Task List_threads_says_so_when_there_are_none()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/threads/active", ActiveThreads());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_threads");

        Assert.False(isError, text);
        Assert.Equal("No active threads found in the server.", text);
    }

    [Fact]
    public async Task A_live_stage_needs_something_to_change_and_a_topic_has_a_length_limit()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{StageId}", FakeDiscordHandler.ChannelJson(StageId, 13, GuildId, "Stage"))
            .On(HttpMethod.Get, $"/stage-instances/{StageId}", StageInstance())
            .On(HttpMethod.Post, "/stage-instances", StageInstance());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var nothing = await CallAsync(server, "set_stage_instance", ("channelId", StageId.ToString()));
        var tooLong = await CallAsync(server, "set_stage_instance", ("channelId", StageId.ToString()), ("topic", new string('x', 121)));

        Assert.Contains("A stage is already live: give a topic or privacy to change it", nothing.Text, StringComparison.Ordinal);
        Assert.Contains("Discord allows at most 120", tooLong.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stage_tools_check_the_channel_and_their_arguments()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Get, $"/channels/{StageId}", FakeDiscordHandler.ChannelJson(StageId, 13, GuildId, "Stage"))
            .On(HttpMethod.Get, $"/stage-instances/{StageId}", FakeDiscordHandler.Error(10067, "Unknown Stage Instance"), HttpStatusCode.NotFound);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var notStage = await CallAsync(server, "set_stage_instance", ("channelId", ChannelId.ToString()), ("topic", "x"));
        var noTopic = await CallAsync(server, "set_stage_instance", ("channelId", StageId.ToString()));
        var badPrivacy = await CallAsync(server, "set_stage_instance", ("channelId", StageId.ToString()), ("topic", "x"), ("privacy", "secret"));
        var endNotStage = await CallAsync(server, "end_stage_instance", ("channelId", ChannelId.ToString()));

        Assert.Contains("is not a stage channel", notStage.Text, StringComparison.Ordinal);
        Assert.Contains("topic is required to start a stage", noTopic.Text, StringComparison.Ordinal);
        Assert.Contains("privacy must be", badPrivacy.Text, StringComparison.Ordinal);
        Assert.Contains("is not a stage channel", endNotStage.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Post || r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Ending_a_stage_deletes_the_instance()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{StageId}", FakeDiscordHandler.ChannelJson(StageId, 13, GuildId, "Stage"))
            .On(HttpMethod.Delete, $"/stage-instances/{StageId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "end_stage_instance", ("channelId", StageId.ToString()));

        Assert.False(isError, text);
        Assert.Contains("Ended the stage", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_guild_only_stage_is_started_with_the_guild_only_privacy_level()
    {
        const ulong stage = 555000000000000013;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{stage}", FakeDiscordHandler.ChannelJson(stage, 13, GuildId, "Stage"))
            .On(HttpMethod.Get, $"/stage-instances/{stage}", FakeDiscordHandler.Error(10067, "Unknown Stage Instance"), HttpStatusCode.NotFound)
            .On(HttpMethod.Post, "/stage-instances", $$"""{"id":"1","guild_id":"{{GuildId}}","channel_id":"{{stage}}","topic":"Hi","privacy_level":2,"discoverable_disabled":false}""");
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var started = await CallAsync(server, "set_stage_instance", ("channelId", stage.ToString()), ("topic", "Hi"), ("privacy", "guild_only"));

        Assert.False(started.IsError, started.Text);
        var posted = Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post && r.PathAndQuery.StartsWith("/stage-instances", StringComparison.Ordinal));
        Assert.Equal(2, JsonNode.Parse(posted.Body!)!["privacy_level"]!.GetValue<int>());
    }

    private static string SearchAnswer(string posts = "")
        => $$"""{"threads":[{{posts}}],"members":[],"has_more":false}""";

    private static string Post()
        => $$$"""
            {"id":"{{{ThreadId}}}","type":11,"guild_id":"{{{GuildId}}}","parent_id":"{{{ForumId}}}","name":"Dark mode","message_count":4,"applied_tags":["{{{FakeDiscordHandler.BugTag}}}"],
             "thread_metadata":{"archived":false,"locked":false,"auto_archive_duration":1440,"archive_timestamp":"2026-12-01T10:00:00+00:00","create_timestamp":"2026-12-01T10:00:00+00:00"}}
            """;

    [Fact]
    public async Task Searching_a_forum_sends_the_title_tags_and_sort_and_lists_the_posts()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Get, $"/channels/{ForumId}/threads/search", SearchAnswer(Post()));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_threads",
            ("channelId", ForumId.ToString()), ("search", "dark & light"), ("tagIds", FakeDiscordHandler.BugTag.ToString()), ("sortBy", "creation_time"), ("limit", 5));

        Assert.False(isError, text);
        Assert.Contains("Found 1 posts:", text, StringComparison.Ordinal);
        Assert.Contains($"**Dark mode** (ID: {ThreadId})", text, StringComparison.Ordinal);
        Assert.Contains("Messages: 4", text, StringComparison.Ordinal);
        Assert.Contains($"Tags: {FakeDiscordHandler.BugTag}", text, StringComparison.Ordinal);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/channels/{ForumId}/threads/search?limit=5&name=dark%20%26%20light&tag={FakeDiscordHandler.BugTag}&sort_by=creation_time");
    }

    [Fact]
    public async Task A_search_with_no_matches_and_one_that_is_still_being_indexed_say_so()
    {
        var empty = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Get, $"/channels/{ForumId}/threads/search", SearchAnswer());
        await using var first = await TestMcpServer.StartAsync(empty, DefaultGuild);
        var (_, none) = await CallAsync(first, "list_threads", ("channelId", ForumId.ToString()), ("search", "nothing"));

        var indexing = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Get, $"/channels/{ForumId}/threads/search", """{"message":"Index not yet available","code":110000,"documents_indexed":12,"retry_after":3}""", System.Net.HttpStatusCode.Accepted);
        await using var second = await TestMcpServer.StartAsync(indexing, DefaultGuild);
        var (_, waiting) = await CallAsync(second, "list_threads", ("channelId", ForumId.ToString()), ("search", "x"));

        Assert.StartsWith("No posts matched the search.", none, StringComparison.Ordinal);
        Assert.Equal("Discord is still indexing this forum (12 posts so far). Try again in 3 seconds.", waiting);
    }

    [Theory]
    [InlineData("noChannel", "channelId (a forum or media channel) is required")]
    [InlineData("status", "status does not combine")]
    [InlineData("limit", "limit must be between")]
    [InlineData("sort", "sortBy must be one of")]
    [InlineData("tag", "tag")]
    [InlineData("text", "is not a forum or media channel")]
    public async Task A_search_refuses_what_it_cannot_run(string problem, string expected)
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Get, $"/channels/{TextParentId}", FakeDiscordHandler.ChannelJson(TextParentId, 0, GuildId, "general"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var args = new List<(string, object?)> { ("search", "x"), ("channelId", problem == "text" ? TextParentId.ToString() : ForumId.ToString()) };
        switch (problem)
        {
            case "noChannel":
                args.RemoveAt(1);
                break;
            case "status":
                args.Add(("status", "archived"));
                break;
            case "limit":
                args.Add(("limit", 26));
                break;
            case "sort":
                args.Add(("sortBy", "newest"));
                break;
            case "tag":
                args.Add(("tagIds", "999"));
                break;
        }

        var (isError, text) = await CallAsync(server, "list_threads", [.. args]);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.DoesNotContain(discord.Requests, r => r.PathAndQuery.Contains("/threads/search", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_search_can_page_sort_both_ways_and_choose_any_or_all_tags()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Get, $"/channels/{ForumId}/threads/search", SearchAnswer(Post()));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "list_threads", ("channelId", ForumId.ToString()), ("tagIds", FakeDiscordHandler.BugTag.ToString()), ("tagSetting", "any"),
            ("sortBy", "last_message_time"), ("sortOrder", "oldest"), ("minId", "100"), ("maxId", "900"), ("offset", 25), ("limit", 5));

        Assert.False(isError, text);
        Assert.Contains(
            discord.Requests,
            r => r.PathAndQuery == $"/channels/{ForumId}/threads/search?limit=5&tag={FakeDiscordHandler.BugTag}&tag_setting=match_some&sort_by=last_message_time&sort_order=asc&min_id=100&max_id=900&offset=25");
    }

    [Fact]
    public async Task Several_tags_default_to_needing_all_of_them_and_the_new_options_alone_start_a_search()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas").Replace("\"available_tags\":[", "\"available_tags\":[{\"id\":\"888000000000000002\",\"name\":\"UI\",\"moderated\":false,\"emoji_id\":null,\"emoji_name\":null},", StringComparison.Ordinal))
            .On(HttpMethod.Get, $"/channels/{ForumId}/threads/search", SearchAnswer(Post()));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var many = await CallAsync(server, "list_threads", ("channelId", ForumId.ToString()), ("tagIds", $"{FakeDiscordHandler.BugTag},888000000000000002"));
        var order = await CallAsync(server, "list_threads", ("channelId", ForumId.ToString()), ("sortOrder", "desc"));

        Assert.False(many.IsError, many.Text);
        Assert.Contains(discord.Requests, r => r.PathAndQuery.Contains("tag_setting=match_all", StringComparison.Ordinal));
        Assert.False(order.IsError, order.Text);
        Assert.Contains(discord.Requests, r => r.PathAndQuery == $"/channels/{ForumId}/threads/search?limit=25&sort_order=desc");
    }

    [Theory]
    [InlineData("tagSetting", "maybe")]
    [InlineData("sortOrder", "sideways")]
    [InlineData("minId", "abc")]
    [InlineData("offset", 9976)]
    public async Task Bad_search_options_are_refused_before_asking_discord(string field, object value)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, _) = await CallAsync(server, "list_threads", ("channelId", ForumId.ToString()), ("search", "x"), (field, value));

        Assert.True(isError);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData("create_thread")]
    [InlineData("list_threads")]
    public async Task A_stage_channel_has_no_threads(string tool)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{StageId}", FakeDiscordHandler.ChannelJson(StageId, 13, GuildId, "Stage"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        (string, object?)[] args = tool == "create_thread" ? [("channelId", StageId.ToString()), ("name", "x")] : [("channelId", StageId.ToString())];

        var (isError, text) = await CallAsync(server, tool, args);

        Assert.True(isError);
        Assert.Contains("cannot contain threads", text, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public async Task A_refused_forum_search_names_the_permissions()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ForumId}", FakeDiscordHandler.ForumJson(ForumId, "ideas"))
            .On(HttpMethod.Get, $"/channels/{ForumId}/threads/search", FakeDiscordHandler.Error(50013, "Missing Permissions"), System.Net.HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "list_threads", ("channelId", ForumId.ToString()), ("search", "hello"));

        Assert.True(isError);
        Assert.Contains("This tool needs: View Channels", text, StringComparison.Ordinal);
    }
}
