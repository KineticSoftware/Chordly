using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>What the live run looks for in the answers of the message tools, taken from those tools with a fake Discord behind them.</summary>
public class LiveMessagesTests
{
    private const string Messages = "/channels/333333333333333333/messages";

    private static readonly string s_channel = ChannelId.ToString();

    private static string Message(ulong id, string content, string? extra = null, string embeds = "[]", string attachments = "[]")
        => FakeDiscordHandler.MessageJson(id, ChannelId, content, extra: extra, embeds: embeds, attachments: attachments);

    private static async Task<(bool IsError, string Text)> AskAsync(FakeDiscordHandler discord, string tool, params (string, object?)[] arguments)
    {
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        return await CallAsync(server, tool, arguments);
    }

    private static async Task HoldsAsync(FakeDiscordHandler discord, string[] expected, string tool, params (string, object?)[] arguments)
    {
        var (isError, text) = await AskAsync(discord, tool, arguments);
        Assert.False(isError, text);
        Assert.True(LiveRun.Missing(text, expected) is null, text);
    }

    [Fact]
    public async Task Every_part_of_the_embed_that_is_sent_is_looked_for_in_what_is_read()
    {
        JsonNode? sent = null;
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Post, Messages, request =>
            {
                sent = JsonNode.Parse(request.Body!);
                return (HttpStatusCode.OK, Message(70, string.Empty));
            })
            .On(HttpMethod.Get, Messages + "/70", _ => (HttpStatusCode.OK, Message(70, string.Empty, embeds: sent!["embeds"]!.ToJsonString())));

        await HoldsAsync(discord, [], "send_message", ("channelId", s_channel), ("embed", LiveMessages.FullEmbed));

        Assert.Equal(LiveMessages.EmbedColor, (int?)sent!["embeds"]![0]!["color"]);
        await HoldsAsync(discord, LiveMessages.FullEmbedShown, "read_messages", ("channelId", s_channel), ("messageId", "70"));
    }

    [Fact]
    public async Task A_long_embed_and_a_file_show_as_the_run_expects()
    {
        var embeds = JsonSerializer.Serialize(new[] { new { title = "Long", description = LiveMessages.LongText, type = "rich" } });
        const string Files = """[{"id":"80","filename":"chordly-read.txt","size":17,"content_type":"text/plain; charset=utf-8","url":"https://cdn.discordapp.com/x","proxy_url":"https://media.discordapp.net/x"}]""";
        var message = Message(70, "a file", embeds: embeds, attachments: Files);
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Messages, $"[{message}]").On(HttpMethod.Get, Messages + "/70", message);

        await HoldsAsync(discord, ["Attachments:", LiveMessages.ReadFile, "Embed: `Long`", "`…"], "read_messages", ("channelId", s_channel));
        await HoldsAsync(discord, ["**Attachments:**", LiveMessages.ReadFile, "Proxy URL: ", LiveMessages.LongEnd], "read_messages", ("channelId", s_channel), ("messageId", "70"));
        Assert.DoesNotContain(LiveMessages.LongEnd, (await AskAsync(discord, "read_messages", ("channelId", s_channel))).Text, StringComparison.Ordinal);
        await HoldsAsync(discord, [LiveMessages.NoMatch("filling", 1)], "search_messages", ("channelId", s_channel), ("searchText", "filling"));
    }

    [Fact]
    public async Task A_reply_shows_as_the_run_expects()
    {
        var reply = FakeDiscordHandler.MessageJson(
            72, ChannelId, "to read 6", type: 19, messageReference: """{"message_id":"70","channel_id":"333333333333333333"}""", referencedMessage: Message(70, "to read 1"));
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Messages, $"[{reply},{Message(71, "between")}]").On(HttpMethod.Get, Messages + "/72", reply);

        var (_, list) = await AskAsync(discord, "read_messages", ("channelId", s_channel));
        var (_, replies) = await AskAsync(discord, "read_messages", ("channelId", s_channel), ("repliesToMessageId", "70"));

        Assert.Contains(LiveMessages.ReplyTo("70"), list, StringComparison.Ordinal);
        Assert.Null(LiveMessages.OrderProblem(list, ["72", "71"]));
        Assert.Null(LiveMessages.OrderProblem(replies, ["72"]));
        await HoldsAsync(discord, [LiveMessages.ReplyTo("70"), "to read 6", "**Replying to:**", "to read 1"], "read_messages", ("channelId", s_channel), ("messageId", "72"));
        await HoldsAsync(discord, [LiveMessages.NoReplies("71")], "read_messages", ("channelId", s_channel), ("repliesToMessageId", "71"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Pins_show_as_the_run_expects(int count)
    {
        var pins = Enumerable.Range(70, count).Select(id => $$"""{"pinned_at":"2026-12-15T12:00:00+00:00","message":{{Message((ulong)id, "pinned")}}}""");
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Messages + "/pins", $$"""{"items":[{{string.Join(',', pins)}}],"has_more":false}""");

        await HoldsAsync(discord, [count == 0 ? LiveMessages.NoPins : LiveMessages.Pinned(count)], "read_messages", ("channelId", s_channel), ("pinned", true));
        Assert.Equal(count, LiveMessages.Ids((await AskAsync(discord, "read_messages", ("channelId", s_channel), ("pinned", true))).Text).Length);
    }

    [Fact]
    public async Task The_hits_of_a_server_wide_search_are_read_from_its_answer()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/messages/search", $$"""{"total_results":9,"messages":[[{{Message(71, "word")}}],[{{Message(70, "word")}}]]}""");

        var (isError, text) = await AskAsync(discord, "search_messages", ("searchText", "word"), ("limit", 2));

        Assert.False(isError, text);
        Assert.Null(LiveMessages.OrderProblem(text, ["71", "70"]));
        Assert.Contains(LiveMessages.TwoOfMore, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hidden_content_shows_as_the_run_expects()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/applications/@me", """{"id":"111111111111111111","name":"test","description":"","bot_public":false,"bot_require_code_grant":false,"verify_key":"x","flags":32768}""")
            .On(HttpMethod.Get, Messages, $"[{Message(70, string.Empty)}]");

        await HoldsAsync(discord, [LiveMessages.ContentHidden], "read_messages", ("channelId", s_channel));
        await HoldsAsync(discord, ["No messages containing 'word'", LiveMessages.ContentHidden], "search_messages", ("channelId", s_channel), ("searchText", "word"));
    }

    [Fact]
    public async Task Nobody_voting_or_reacting_shows_as_the_run_expects()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/333333333333333333/polls/70/answers/2", """{"users":[]}""")
            .OnPath(HttpMethod.Get, path => path.Contains("/reactions/", StringComparison.Ordinal), "[]");

        await HoldsAsync(discord, [LiveMessages.NobodyVoted], "get_poll_voters", ("channelId", s_channel), ("messageId", "70"), ("answerId", 2), ("count", 1));
        await HoldsAsync(discord, [LiveMessages.NoSuperReaction], "get_reactions", ("channelId", s_channel), ("messageId", "70"), ("emoji", "👍"), ("type", "super"));
    }

    [Fact]
    public async Task A_match_in_a_channel_and_who_reacted_show_as_the_run_expects()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, Messages, $"[{Message(70, "a word")}]")
            .OnPath(HttpMethod.Get, path => path.Contains("/reactions/", StringComparison.Ordinal), """[{"id":"111111111111111111","username":"test","discriminator":"0","avatar":null,"bot":true}]""");

        await HoldsAsync(discord, [LiveMessages.OneMatch], "search_messages", ("channelId", s_channel), ("searchText", "word"));
        await HoldsAsync(discord, ["(ID: 111111111111111111)"], "get_reactions", ("channelId", s_channel), ("messageId", "70"), ("emoji", "chordly_live_msg:80"));
    }

    [Fact]
    public async Task An_answer_is_judged_again_until_it_is_right_or_the_tries_are_used_up()
    {
        var asked = 0;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, Messages, _ => (HttpStatusCode.OK, ++asked == 1 ? "[]" : $"[{Message(70, "late")}]"));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        var run = LiveRun.ForUnitTest(server.Client);

        Assert.True(await run.JudgeAsync("read_messages", "late", answer => LiveMessages.Problem(answer, ["70"], []), 2, ("channelId", s_channel)));
        Assert.Equal("it is wrong", await run.SettlesAsync("read_messages", "no line", _ => "it is wrong", 1, ("channelId", s_channel)));
        Assert.Null(await run.SettlesAsync("read_messages", "no line", _ => null, 1, ("channelId", s_channel)));
        Assert.Null(await run.SettlesAsync("read_messages", "an error while waiting", _ => null, 5, ("channelId", "not an ID")));
        Assert.False(await run.JudgeAsync("read_messages", "wrong", _ => "it is wrong", 1, ("channelId", s_channel)));
        Assert.False(await run.JudgeAsync("read_messages", "an error", _ => null, 5, ("channelId", "not an ID")));

        Assert.Equal(["late", "an error while waiting", "wrong", "an error"], run.Steps.Select(step => step.Step));
        Assert.Equal([false, true, true, true], run.Steps.Select(LiveRun.Fails));
        Assert.Equal("it is wrong", run.Steps[2].Note);
        Assert.Equal(9, asked); // two, then three for each read that stays wrong, as it is given a moment, and one that is right at once
    }

    [Fact]
    public async Task Following_a_channel_shows_as_the_run_expects()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, "/channels/333333333333333333", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "followed"))
            .On(HttpMethod.Post, "/channels/5/followers", """{"channel_id":"5","webhook_id":"90"}""")
            .On(HttpMethod.Get, "/channels/333333333333333333/webhooks", $"[{Follower(90)},{Follower(91)}]");

        await HoldsAsync(discord, [LiveMessages.Followed], "follow_announcement_channel", ("channelId", "5"), ("targetChannelId", s_channel));
        await HoldsAsync(discord, [LiveMessages.TwoWebhooks], "get_webhooks", ("channelId", s_channel));

        static string Follower(ulong id)
            => $$"""{"id":"{{id}}","type":2,"guild_id":"{{GuildId}}","channel_id":"{{ChannelId}}","name":"news","avatar":null,"application_id":null,"source_guild":{"id":"{{GuildId}}","name":"x","icon":null},"source_channel":{"id":"5","name":"news"} }""";
    }

    [Fact]
    public async Task A_reason_in_the_audit_log_shows_as_the_run_expects()
    {
        const string Given = "Prüfung ✓ 確認 word";
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Get,
            $"/guilds/{GuildId}/audit-logs",
            $$"""{"audit_log_entries":[{"id":"95","user_id":"111111111111111111","target_id":"{{ChannelId}}","action_type":73,"reason":"{{Given}}","options":{"count":"3"} }],"users":[],"webhooks":[],"integrations":[],"threads":[],"application_commands":[],"auto_moderation_rules":[],"guild_scheduled_events":[]}""");

        await HoldsAsync(discord, [LiveMessages.Reason(Given)], "get_audit_log", ("userId", "111111111111111111"), ("actionType", "MessageBulkDelete"), ("limit", 10));
    }

    [Theory]
    [InlineData(50034, "A message provided was too old to bulk delete", HttpStatusCode.BadRequest, "Discord API error 400")]
    [InlineData(50013, "Missing Permissions", HttpStatusCode.Forbidden, "Manage Messages")]
    public async Task A_refused_delete_says_what_the_run_expects(int code, string message, HttpStatusCode status, string also)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, Messages + "/bulk-delete", FakeDiscordHandler.Error(code, message), status);

        var (isError, text) = await AskAsync(discord, "delete_message", ("channelId", s_channel), ("messageIds", new[] { "70", LiveMessages.IdAt(DateTimeOffset.UtcNow) }));

        Assert.True(isError);
        Assert.Null(LiveRun.Missing(text, [$"Discord error {code}", also]));
    }

    [Fact]
    public void An_ID_made_for_a_time_stands_for_that_time()
    {
        var time = new DateTimeOffset(2026, 12, 1, 2, 3, 4, TimeSpan.Zero);

        Assert.Equal(time, NetCord.Snowflake.Timestamp(ulong.Parse(LiveMessages.IdAt(time))));
    }

    [Fact]
    public void A_new_word_is_new_and_has_only_letters()
    {
        var word = LiveMessages.NewWord();

        Assert.All(word, letter => Assert.True(char.IsAsciiLetterLower(letter)));
        Assert.NotEqual(word, LiveMessages.NewWord());
    }

    [Theory]
    [InlineData("1", "3", true)]
    [InlineData("1,2", "", true)]
    [InlineData("3", "", false)]
    [InlineData("1", "2", false)]
    public void A_listed_or_missing_message_is_noticed(string wanted, string unwanted, bool right)
    {
        const string Answer = "**Found 2 messages:** \n- (ID: 1) **[a]** (Author ID: 9) `t`: ```x```\n- (ID: 2) **[a]** (Author ID: 9) `t`: ```x```";

        Assert.Equal(right, LiveMessages.Problem(Answer, wanted.Split(','), unwanted.Split(',')) is null);
        Assert.Null(LiveMessages.OrderProblem(Answer, ["1", "2"]));
        Assert.NotNull(LiveMessages.OrderProblem(Answer, ["2", "1"]));
    }

    [Fact]
    public void The_message_that_pings_is_silent_and_a_file_is_what_it_was_made_from()
    {
        Assert.Equal(NetCord.MessageFlags.SuppressNotifications, LiveMessages.Pinging("@everyone").Flags);
        using var bytes = LiveMessages.Bytes("data:text/plain;base64,YWJj");
        Assert.Equal("abc"u8.ToArray(), bytes.ToArray());
        var message = LiveMessages.WithFile("text", "a.txt", bytes);
        Assert.Null(message.Embeds);
        Assert.Equal("a.txt", Assert.Single(message.Attachments!).FileName);
        Assert.Equal("T", Assert.Single(LiveMessages.WithFile("text", "a.txt", bytes, "T", "D").Embeds!).Title);
    }
}
