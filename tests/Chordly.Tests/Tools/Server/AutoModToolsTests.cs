using System.Net;
using System.Text.Json;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Tools.Server;

/// <summary>The audit log and the auto-moderation rule tools.</summary>
public class AutoModToolsTests
{
    private const ulong UserId = 222222222222222222;

    private static readonly string DefaultGuild = GuildId.ToString();

    private const ulong RuleId = 800000000000000001;

    private const ulong Alert = 555000000000000009;

    private static string AuditJson(params (ulong Id, int Action, string? Reason)[] entries)
    {
        var items = entries.Select(e =>
            $"{{\"id\":\"{e.Id}\",\"target_id\":\"999\",\"user_id\":\"{UserId}\",\"action_type\":{e.Action},\"changes\":[{{\"key\":\"nick\",\"new_value\":\"x\"}}],\"reason\":{(e.Reason is null ? "null" : $"\"{e.Reason}\"")}}}");
        return $"{{\"audit_log_entries\":[{string.Join(',', items)}],"
            + $"\"users\":[{{\"id\":\"{UserId}\",\"username\":\"mod\",\"discriminator\":\"0\",\"avatar\":null}}],"
            + "\"webhooks\":[],\"integrations\":[],\"threads\":[],\"guild_scheduled_events\":[],\"auto_moderation_rules\":[],\"application_commands\":[]}";
    }

    private static string RuleJson(string name = "No links", int trigger = 1, bool enabled = true)
        => $$$"""
            {"id":"{{{RuleId}}}","guild_id":"{{{GuildId}}}","name":"{{{name}}}","creator_id":"{{{UserId}}}","event_type":1,"trigger_type":{{{trigger}}},
             "trigger_metadata":{"keyword_filter":["badword"],"regex_patterns":[],"presets":[],"allow_list":[],"mention_total_limit":null},
             "actions":[{"type":1,"metadata":{}},{"type":2,"metadata":{"channel_id":"{{{Alert}}}"}}],"enabled":{{{enabled.ToString().ToLowerInvariant()}}},"exempt_roles":[],"exempt_channels":[]}
            """;

    private static JsonElement Body(FakeDiscordHandler discord, string method)
        => JsonElement.Parse(discord.Requests.Last(r => r.Method.Method == method).Body!);

    [Fact]
    public async Task The_audit_log_lists_who_did_what_and_passes_the_filters_on()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", AuditJson((900000000000000002, 22, "spam"), (900000000000000001, 24, null)));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_audit_log", ("userId", UserId.ToString()), ("actionType", "guild_user_ban_add"), ("limit", 2));

        Assert.False(isError, text);
        Assert.Contains($"- 900000000000000002 | ", text, StringComparison.Ordinal);
        Assert.Contains($"mod ({UserId}) | GuildUserBanAdd | target 999 | changed: nick | reason: spam", text, StringComparison.Ordinal);
        Assert.Contains("More may follow: pass before=900000000000000001.", text, StringComparison.Ordinal);
        var query = discord.Requests.Single().PathAndQuery;
        Assert.Contains($"user_id={UserId}", query, StringComparison.Ordinal);
        Assert.Contains("action_type=22", query, StringComparison.Ordinal);
        Assert.Contains("limit=2", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_audit_log_says_so_when_empty_and_refuses_bad_filters()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", AuditJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var empty = await CallAsync(server, "get_audit_log");
        var badAction = await CallAsync(server, "get_audit_log", ("actionType", "explode"));
        var badLimit = await CallAsync(server, "get_audit_log", ("limit", 101));

        Assert.Equal("No audit log entries found.", empty.Text);
        Assert.Contains("actionType must be one of", badAction.Text, StringComparison.Ordinal);
        Assert.Contains("between 1 and 100", badLimit.Text, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public async Task A_403_on_the_audit_log_names_view_audit_log()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", FakeDiscordHandler.Error(50013, "Missing Permissions"), HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_audit_log");

        Assert.True(isError);
        Assert.Contains("View Audit Log", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Auto_moderation_rules_are_listed_or_shown_one_at_a_time()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/auto-moderation/rules", $"[{RuleJson()}]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}", RuleJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var list = await CallAsync(server, "get_automod_rules");
        var one = await CallAsync(server, "get_automod_rules", ("ruleId", RuleId.ToString()));

        Assert.Contains("Retrieved 1 auto moderation rules", list.Text, StringComparison.Ordinal);
        Assert.Contains($"- No links (ID: {RuleId}) | Keyword on MessageSend | enabled | actions: BlockMessage, SendAlertMessage to {Alert} | keywords: badword", list.Text, StringComparison.Ordinal);
        Assert.StartsWith("No links (ID:", one.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_audit_log_pages_back_from_an_entry_accepts_a_numeric_action_and_shows_an_unknown_actor_and_the_rule()
    {
        const string json = """
            {"audit_log_entries":[{"id":"900000000000000005","target_id":null,"user_id":null,"action_type":145,"changes":[],"options":{"auto_moderation_rule_name":"No links"},"reason":null}],
             "users":[],"webhooks":[],"integrations":[],"threads":[],"guild_scheduled_events":[],"auto_moderation_rules":[],"application_commands":[]}
            """;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", json);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_audit_log", ("before", "900000000000000009"), ("actionType", "145"));

        Assert.False(isError, text);
        Assert.Contains("| unknown | ", text, StringComparison.Ordinal);
        Assert.Contains("| rule No links", text, StringComparison.Ordinal);
        var query = discord.Requests.Single().PathAndQuery;
        Assert.Contains("before=900000000000000009", query, StringComparison.Ordinal);
        Assert.Contains("action_type=145", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rule_is_described_with_every_kind_of_setting_it_has()
    {
        var keywords = string.Join(',', Enumerable.Range(1, 12).Select(i => $"\"word{i}\""));
        var rule = $$$"""
            {"id":"{{{RuleId}}}","guild_id":"{{{GuildId}}}","name":"Everything","creator_id":"{{{UserId}}}","event_type":1,"trigger_type":1,
             "trigger_metadata":{"keyword_filter":[{{{keywords}}}],"regex_patterns":["a","b"],"presets":[1,2],"allow_list":["ok"],"mention_total_limit":5},
             "actions":[{"type":3,"metadata":{"duration_seconds":600}}],"enabled":false,"exempt_roles":["1","2"],"exempt_channels":["3"]}
            """;
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/auto-moderation/rules", $"[{rule}]");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "get_automod_rules");

        Assert.False(isError, text);
        Assert.Contains("| disabled | actions: Timeout for 600s", text, StringComparison.Ordinal);
        Assert.Contains("(+2 more)", text, StringComparison.Ordinal);
        Assert.Contains("| regex: 2 patterns", text, StringComparison.Ordinal);
        Assert.Contains("| presets: ", text, StringComparison.Ordinal);
        Assert.Contains("| allowed: 1", text, StringComparison.Ordinal);
        Assert.Contains("| mention limit: 5", text, StringComparison.Ordinal);
        Assert.Contains("| exempt roles: 2, channels: 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_preset_rule_that_blocks_a_users_interaction_sends_the_presets_and_that_action()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/auto-moderation/rules", RuleJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_automod_rule",
            ("name", "Presets"), ("triggerType", "keyword_preset"), ("presets", new[] { "profanity", "sexual_content", "slurs" }), ("blockUserInteraction", true));

        Assert.False(isError, text);
        var body = Body(discord, "POST");
        Assert.Equal(3, body.GetProperty("trigger_metadata").GetProperty("presets").GetArrayLength());
        Assert.Equal(4, body.GetProperty("actions")[0].GetProperty("type").GetInt32());
    }

    [Theory]
    [InlineData("exemptRoleIds", 21, "at most 20 roles")]
    [InlineData("exemptChannelIds", 51, "at most 50 channels")]
    [InlineData("keywords", 1001, "keywords can list at most 1000")]
    [InlineData("regexPatterns", 11, "at most 10 patterns")]
    [InlineData("allowList", 1001, "allowList can list at most 100 words for keyword and member_profile rules, and 1000")]
    public async Task A_rule_refuses_lists_longer_than_discord_allows(string key, int count, string expected)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);
        object value = key.StartsWith("exempt", StringComparison.Ordinal)
            ? string.Join(',', Enumerable.Range(1, count).Select(i => 600000000000000000L + i))
            : Enumerable.Range(1, count).Select(i => $"w{i}").ToArray();

        List<(string, object?)> arguments = [("name", "r"), ("triggerType", "keyword"), ("blockMessage", true), (key, value)];
        if (key != "keywords")
        {
            arguments.Add(("keywords", new[] { "x" }));
        }

        var (isError, text) = await CallAsync(server, "save_automod_rule", [.. arguments]);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rule_refuses_a_block_message_over_150_characters()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("name", "r"), ("triggerType", "keyword"), ("keywords", new[] { "x" }), ("blockMessageText", new string('x', 151)));

        Assert.True(isError);
        Assert.Contains("at most 150 characters", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Creating_a_keyword_rule_sends_the_trigger_actions_and_exemptions()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/auto-moderation/rules", RuleJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(
            server, "save_automod_rule",
            ("name", "No links"), ("triggerType", "keyword"), ("keywords", new[] { "badword", "*spam*" }), ("regexPatterns", new[] { "a{1,3}" }),
            ("blockMessage", true), ("blockMessageText", "No."), ("alertChannelId", Alert.ToString()), ("timeoutSeconds", 60),
            ("exemptRoleIds", "600000000000000001"), ("reason", "setup"));

        Assert.False(isError, text);
        Assert.Contains("Created auto moderation rule: No links", text, StringComparison.Ordinal);
        var body = Body(discord, "POST");
        Assert.Equal(1, body.GetProperty("trigger_type").GetInt32());
        Assert.Equal(1, body.GetProperty("event_type").GetInt32());
        Assert.True(body.GetProperty("enabled").GetBoolean());
        Assert.Equal(2, body.GetProperty("trigger_metadata").GetProperty("keyword_filter").GetArrayLength());
        Assert.Equal("a{1,3}", body.GetProperty("trigger_metadata").GetProperty("regex_patterns")[0].GetString());
        var actions = body.GetProperty("actions");
        Assert.Equal(3, actions.GetArrayLength());
        Assert.Equal("No.", actions[0].GetProperty("metadata").GetProperty("custom_message").GetString());
        Assert.Equal(60, actions[2].GetProperty("metadata").GetProperty("duration_seconds").GetInt32());
        Assert.Equal("600000000000000001", body.GetProperty("exempt_roles")[0].ToString());
    }

    [Theory]
    [InlineData("keyword", "keywords or regexPatterns")]
    [InlineData("keyword_preset", "presets")]
    [InlineData("mention_spam", "mentionLimit")]
    public async Task A_rule_must_have_the_fields_its_trigger_needs(string trigger, string missing)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("name", "r"), ("triggerType", trigger), ("blockMessage", true));

        Assert.True(isError);
        Assert.Contains($"A {trigger} rule needs {missing}.", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Creating_a_rule_needs_a_name_a_trigger_and_an_action()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var noAction = await CallAsync(server, "save_automod_rule", ("name", "r"), ("triggerType", "spam"));
        var noTrigger = await CallAsync(server, "save_automod_rule", ("name", "r"), ("blockMessage", true));
        var noName = await CallAsync(server, "save_automod_rule", ("triggerType", "spam"), ("blockMessage", true));

        Assert.Contains("needs at least one action", noAction.Text, StringComparison.Ordinal);
        Assert.Contains("triggerType is required", noTrigger.Text, StringComparison.Ordinal);
        Assert.Contains("name is required", noName.Text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Editing_a_rule_changes_only_what_was_given_and_cannot_change_the_trigger()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}", RuleJson(enabled: false));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var paused = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), ("enabled", false));
        var retarget = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), ("triggerType", "spam"));
        var nothing = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()));

        Assert.False(paused.IsError, paused.Text);
        Assert.Contains("disabled", paused.Text, StringComparison.Ordinal);
        var body = Body(discord, "PATCH");
        Assert.False(body.GetProperty("enabled").GetBoolean());
        Assert.False(body.TryGetProperty("actions", out _));
        Assert.False(body.TryGetProperty("name", out _));
        Assert.Contains("cannot be changed", retarget.Text, StringComparison.Ordinal);
        Assert.Contains("Nothing to change", nothing.Text, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public async Task Deleting_a_rule_names_it()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}", RuleJson())
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}", string.Empty, HttpStatusCode.NoContent);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "delete_automod_rule", ("ruleId", RuleId.ToString()));

        Assert.False(isError, text);
        Assert.Contains($"Deleted auto moderation rule **No links** (ID: {RuleId})", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_timeout_action_over_28_days_is_refused()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("name", "r"), ("triggerType", "spam"), ("timeoutSeconds", 2_419_201));

        Assert.True(isError);
        Assert.Contains("between 1 and 2419200", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task The_audit_log_can_be_narrowed_to_what_was_changed()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/audit-logs", AuditJson((900000000000000002, 22, "spam"), (900000000000000001, 24, null)));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var hit = await CallAsync(server, "get_audit_log", ("targetId", "999"));
        var miss = await CallAsync(server, "get_audit_log", ("targetId", "12345"));
        var bad = await CallAsync(server, "get_audit_log", ("targetId", "someone"));

        Assert.False(hit.IsError, hit.Text);
        Assert.Contains("target 999", hit.Text, StringComparison.Ordinal);
        Assert.Contains("Checked the 2 newest entries", hit.Text, StringComparison.Ordinal);
        Assert.False(miss.IsError, miss.Text);
        Assert.Contains("No audit log entries about 12345 in the 2 newest entries checked", miss.Text, StringComparison.Ordinal);
        Assert.True(bad.IsError);
        Assert.Contains("targetId", bad.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("keyword")]
    [InlineData("member_profile")]
    public async Task A_new_keyword_or_profile_rule_allows_at_most_100_words_through(string trigger)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var words = Enumerable.Range(1, 101).Select(i => $"w{i}").ToArray();

        var (isError, text) = await CallAsync(
            server, "save_automod_rule", ("name", "r"), ("triggerType", trigger), ("keywords", new[] { "x" }), ("allowList", words), ("blockUserInteraction", true));

        Assert.True(isError);
        Assert.Contains("allowList can list at most 100 words for keyword and member_profile rules", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_new_preset_rule_may_allow_more_than_100_words_through()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/auto-moderation/rules", RuleJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var words = Enumerable.Range(1, 101).Select(i => $"w{i}").ToArray();

        var (isError, text) = await CallAsync(
            server, "save_automod_rule", ("name", "r"), ("triggerType", "keyword_preset"), ("presets", new[] { "slurs" }), ("allowList", words), ("blockMessage", true));

        Assert.False(isError, text);
        Assert.Equal(101, Body(discord, "POST").GetProperty("trigger_metadata").GetProperty("allow_list").GetArrayLength());
    }

    [Theory]
    [InlineData("blockMessage", false)]
    [InlineData("blockUserInteraction", false)]
    [InlineData("alertChannelId", "")]
    public async Task An_edit_that_would_leave_a_rule_with_no_action_is_refused(string key, object value)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), ("enabled", false), (key, value));

        Assert.True(isError);
        Assert.Contains("would leave the rule with no action", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task An_edit_may_turn_one_action_off_while_giving_another()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}", RuleJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), ("blockMessage", false), ("alertChannelId", Alert.ToString()));

        Assert.False(isError, text);
        var actions = Body(discord, "PATCH").GetProperty("actions");
        Assert.Equal(1, actions.GetArrayLength());
        Assert.Equal(2, actions[0].GetProperty("type").GetInt32());
    }

    [Fact]
    public async Task A_bad_alert_channel_is_reported_under_the_argument_that_takes_it()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("name", "r"), ("triggerType", "spam"), ("alertChannelId", "abc"));

        Assert.True(isError);
        Assert.Contains("alertChannelId", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("keywords", 61, "Each word in keywords can be at most 60 characters.")]
    [InlineData("allowList", 61, "Each word in allowList can be at most 60 characters.")]
    [InlineData("regexPatterns", 261, "Each pattern in regexPatterns can be at most 260 characters.")]
    public async Task A_rule_refuses_a_word_or_pattern_longer_than_discord_allows(string key, int length, string expected)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        List<(string, object?)> arguments = [("name", "r"), ("triggerType", "keyword"), ("blockMessage", true), (key, new[] { new string('x', length) })];
        if (key != "keywords")
        {
            arguments.Add(("keywords", new[] { "x" }));
        }

        var (isError, text) = await CallAsync(server, "save_automod_rule", [.. arguments]);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_rule_accepts_words_patterns_and_allow_lists_right_at_the_limits()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/auto-moderation/rules", RuleJson());
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        var allowed = Enumerable.Range(1, 100).Select(i => $"w{i}").ToArray();

        // 60 characters that each take two UTF-16 units, so a count of units would wrongly refuse them.
        var faces = string.Concat(Enumerable.Repeat("\U0001F600", 60));

        var (isError, text) = await CallAsync(
            server, "save_automod_rule", ("name", "r"), ("triggerType", "keyword"), ("keywords", new[] { new string('x', 60), faces }),
            ("regexPatterns", new[] { new string('y', 260) }), ("allowList", allowed), ("blockMessage", true));

        Assert.False(isError, text);
        Assert.Equal(100, Body(discord, "POST").GetProperty("trigger_metadata").GetProperty("allow_list").GetArrayLength());
    }

    [Theory]
    [InlineData("spam", null)]
    [InlineData("keyword_preset", "presets")]
    [InlineData("member_profile", "keywords")]
    public async Task A_new_rule_that_cannot_time_members_out_refuses_a_timeout(string trigger, string? field)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        List<(string, object?)> arguments = [("name", "r"), ("triggerType", trigger), ("timeoutSeconds", 60)];
        if (field is not null)
        {
            arguments.Add((field, field == "presets" ? ["slurs"] : new[] { "x" }));
        }

        var (isError, text) = await CallAsync(server, "save_automod_rule", [.. arguments]);

        Assert.True(isError);
        Assert.Contains($"A {trigger} rule cannot time members out: timeoutSeconds is only for keyword and mention_spam rules.", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task A_new_mention_spam_rule_may_time_members_out()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/auto-moderation/rules", RuleJson(trigger: 5));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("name", "r"), ("triggerType", "mention_spam"), ("mentionLimit", 5), ("timeoutSeconds", 60));

        Assert.False(isError, text);
    }

    [Theory]
    [InlineData(3, "timeoutSeconds", "timeoutSeconds is only for keyword and mention_spam rules")]
    [InlineData(1, "allowList", "allowList can list at most 100 words for keyword and member_profile rules")]
    [InlineData(6, "allowList", "allowList can list at most 100 words for keyword and member_profile rules")]
    public async Task An_edit_reads_the_rule_to_refuse_what_its_type_does_not_allow(int trigger, string key, string expected)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}", RuleJson(trigger: trigger));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        object value = key == "allowList" ? Enumerable.Range(1, 101).Select(i => $"w{i}").ToArray() : 60;

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), (key, value));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Equal(HttpMethod.Get, Assert.Single(discord.Requests).Method);
    }

    [Theory]
    [InlineData(1, "timeoutSeconds")]
    [InlineData(4, "allowList")]
    public async Task An_edit_the_rules_type_allows_is_sent_after_reading_the_rule(int trigger, string key)
    {
        var route = $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, route, RuleJson(trigger: trigger)).On(HttpMethod.Patch, route, RuleJson(trigger: trigger));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        object value = key == "allowList" ? Enumerable.Range(1, 101).Select(i => $"w{i}").ToArray() : 60;

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), (key, value));

        Assert.False(isError, text);
        Assert.Equal([HttpMethod.Get, HttpMethod.Patch], discord.Requests.Select(r => r.Method));
    }

    /// <summary>A trigger setting by argument name, with a value that is valid for the types that take it.</summary>
    private static object Setting(string key) => key switch
    {
        "mentionLimit" => 5,
        "mentionRaidProtection" => false,
        "presets" => new[] { "slurs" },
        _ => new[] { "x" },
    };

    [Theory]
    [InlineData("spam", null, "keywords", "keyword and member_profile")]
    [InlineData("keyword_preset", "presets", "regexPatterns", "keyword and member_profile")]
    [InlineData("mention_spam", "mentionLimit", "allowList", "keyword, member_profile and keyword_preset")]
    [InlineData("keyword", "keywords", "presets", "keyword_preset")]
    [InlineData("keyword", "keywords", "mentionLimit", "mention_spam")]
    [InlineData("member_profile", "keywords", "mentionRaidProtection", "mention_spam")]
    public async Task A_new_rule_refuses_a_setting_that_belongs_to_another_type(string trigger, string? needed, string key, string types)
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);
        List<(string, object?)> arguments = [("name", "r"), ("triggerType", trigger), ("blockUserInteraction", true), (key, Setting(key))];
        if (needed is not null)
        {
            arguments.Add((needed, Setting(needed)));
        }

        var (isError, text) = await CallAsync(server, "save_automod_rule", [.. arguments]);

        Assert.True(isError);
        Assert.Contains($"A {trigger} rule cannot take {key}: {key} is only for {types} rules.", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Theory]
    [InlineData(3, "keywords")]
    [InlineData(1, "presets")]
    [InlineData(4, "mentionLimit")]
    [InlineData(1, "mentionRaidProtection")]
    [InlineData(5, "allowList")]
    public async Task An_edit_refuses_a_setting_that_belongs_to_another_type(int trigger, string key)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}", RuleJson(trigger: trigger));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), (key, Setting(key)));

        Assert.True(isError);
        Assert.Contains($"rule cannot take {key}", text, StringComparison.Ordinal);
        Assert.Equal(HttpMethod.Get, Assert.Single(discord.Requests).Method);
    }

    [Theory]
    [InlineData(1, "keywords")]
    [InlineData(6, "regexPatterns")]
    [InlineData(4, "presets")]
    [InlineData(5, "mentionRaidProtection")]
    public async Task An_edit_may_change_a_setting_that_belongs_to_the_rules_type(int trigger, string key)
    {
        var route = $"/guilds/{GuildId}/auto-moderation/rules/{RuleId}";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, route, RuleJson(trigger: trigger)).On(HttpMethod.Patch, route, RuleJson(trigger: trigger));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild);

        var (isError, text) = await CallAsync(server, "save_automod_rule", ("ruleId", RuleId.ToString()), (key, Setting(key)));

        Assert.False(isError, text);
        Assert.Equal([HttpMethod.Get, HttpMethod.Patch], discord.Requests.Select(r => r.Method));
    }
}
