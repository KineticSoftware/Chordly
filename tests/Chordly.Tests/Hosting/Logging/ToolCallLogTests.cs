using System.Text.Json;
using Chordly.Hosting.Logging;
using Chordly.Tests.Support;
using Microsoft.Extensions.Logging;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Hosting.Logging;

/// <summary>The console is what an operator watches: one line per tool call that says what ran, how it ended and how long it took.</summary>
public class ToolCallLogTests
{
    private static readonly string DefaultGuild = GuildId.ToString();

    private static HttpResponseMessage Limited()
    {
        HttpResponseMessage response = new(System.Net.HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"message":"You are being rate limited.","retry_after":0.0,"global":false}""", System.Text.Encoding.UTF8, "application/json"),
        };
        response.Headers.Add("X-RateLimit-Scope", "user");
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        return response;
    }

    private static JsonElement Json(string text) => JsonElement.Parse(text);

    private static IReadOnlyList<(LogLevel Level, string Message)> ToolLines(CapturedLogs logs)
        => [.. logs.Lines.Where(l => l.Category == ToolCallLog.Category).Select(l => (l.Level, l.Message))];

    [Fact]
    public async Task A_successful_read_logs_one_line_with_tool_kind_arguments_and_time()
    {
        var logs = new CapturedLogs();
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, logs: logs);

        await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        var (level, message) = Assert.Single(ToolLines(logs));
        Assert.Equal(LogLevel.Information, level);
        Assert.StartsWith($"get_channel read channelId=\"{ChannelId}\" -> ok ", message, StringComparison.Ordinal);
        Assert.Contains(" ms, ", message, StringComparison.Ordinal);
        Assert.EndsWith(" chars", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Writes_and_destructive_calls_are_labelled_so_they_stand_out()
    {
        var logs = new CapturedLogs();
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general");
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", channel)
            .On(HttpMethod.Delete, $"/channels/{ChannelId}", channel)
            .On(HttpMethod.Post, $"/channels/{ChannelId}/messages", FakeDiscordHandler.MessageJson(999, ChannelId, "hi"));
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, logs: logs);

        await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hi"));
        await CallAsync(server, "delete_channel", ("channelId", ChannelId.ToString()));

        var lines = ToolLines(logs).Select(l => l.Message).ToArray();
        Assert.Contains(lines, l => l.StartsWith("send_message write ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("delete_channel DESTRUCTIVE ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_tool_that_reports_an_error_is_a_warning_with_the_reason()
    {
        var logs = new CapturedLogs();
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.Error(50001, "Missing Access"), System.Net.HttpStatusCode.Forbidden);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, logs: logs);

        await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        var (level, message) = Assert.Single(ToolLines(logs));
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("-> ERROR ", message, StringComparison.Ordinal);
        Assert.Contains("Missing Access", message, StringComparison.Ordinal);
    }

    /// <summary>What each level of <c>Logging__LogLevel__Chordly.Tools</c> lets through: a good call, one Discord refuses, one the filter refuses and one that crashes.</summary>
    [Theory]
    [InlineData(LogLevel.Information, new[] { LogLevel.Information, LogLevel.Warning, LogLevel.Warning, LogLevel.Error })]
    [InlineData(LogLevel.Warning, new[] { LogLevel.Warning, LogLevel.Warning, LogLevel.Error })]
    [InlineData(LogLevel.Error, new[] { LogLevel.Error })]
    [InlineData(LogLevel.None, new LogLevel[0])]
    public async Task The_log_level_decides_which_calls_are_logged(LogLevel level, LogLevel[] expected)
    {
        const ulong Hidden = ChannelId + 1;
        var logs = new CapturedLogs();
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"))
            .On(HttpMethod.Get, $"/channels/{Hidden}", FakeDiscordHandler.Error(50001, "Missing Access"), System.Net.HttpStatusCode.Forbidden)
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", "not json");
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, configure: o => o.Tools.ReadOnly = true, logs: logs, toolLogLevel: level);

        await CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));
        await CallAsync(server, "get_channel", ("channelId", Hidden.ToString()));
        await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hi"));
        await CallAsync(server, "list_roles");

        var lines = ToolLines(logs);
        Assert.Equal(expected, lines.Select(l => l.Level));
        if (level == LogLevel.Warning)
        {
            Assert.StartsWith($"get_channel read channelId=\"{Hidden}\" -> ERROR ", lines[0].Message, StringComparison.Ordinal);
            Assert.Contains("Missing Access", lines[0].Message, StringComparison.Ordinal);
        }

        if (lines.Count > 0)
        {
            Assert.StartsWith("list_roles read -> FAILED ", lines[^1].Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_call_refused_by_the_tool_filter_is_logged_too()
    {
        var logs = new CapturedLogs();
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild, configure: o => o.Tools.ReadOnly = true, logs: logs);

        await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hi"));

        Assert.Contains(ToolLines(logs), l => l.Level == LogLevel.Warning && l.Message.StartsWith("send_message ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_call_that_hits_the_time_limit_is_logged_as_an_error()
    {
        var logs = new CapturedLogs();
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Post, $"/channels/{ChannelId}/messages", FakeDiscordHandler.MessageJson(999, ChannelId, "hi"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));
        discord.Override = r => r.Method == HttpMethod.Post ? Limited() : null;
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, toolCallTimeoutSeconds: 1, logs: logs);

        await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hi"));

        Assert.Contains(ToolLines(logs), l => l.Level == LogLevel.Warning && l.Message.Contains("did not complete the request within 1s", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Secrets_and_long_values_never_flood_or_leak_into_the_log()
    {
        var logs = new CapturedLogs();
        const string secretUrl = "https://discord.com/api/webhooks/123456789012345678/SECRET-TOKEN-VALUE";
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild, logs: logs);

        await CallAsync(server, "send_webhook_message", ("webhookUrl", secretUrl), ("content", new string('x', 500)));

        var line = Assert.Single(ToolLines(logs)).Message;
        Assert.DoesNotContain("SECRET-TOKEN-VALUE", line, StringComparison.Ordinal);
        Assert.Contains("webhookUrl=<hidden>", line, StringComparison.Ordinal);
        Assert.Contains("(500 chars)", line, StringComparison.Ordinal);
        Assert.True(line.Length < 400, line);
    }

    [Fact]
    public void Arguments_are_shown_short_and_readable()
    {
        var args = new Dictionary<string, JsonElement>
        {
            ["channelId"] = Json("\"123\""),
            ["count"] = Json("10"),
            ["pinned"] = Json("true"),
            ["note"] = Json("\"line one\\nline two\""),
            ["roles"] = Json("[\"1\",\"2\"]"),
            ["many"] = Json("[" + string.Join(',', Enumerable.Range(0, 40)) + "]"),
            ["image"] = Json("\"" + new string('A', 5000) + "\""),
            ["botToken"] = Json("\"abc\""),
            ["nothing"] = Json("null"),
        };

        var text = ToolCallLog.FormatArguments(args);

        Assert.Equal("channelId=\"123\" count=10 pinned=true note=\"line one line two\" roles=[\"1\",\"2\"] many=[40 items] image=<5000 chars> botToken=<hidden> nothing=null", text);
    }

    [Fact]
    public void Text_is_cut_trimmed_and_counted_the_same_way_whether_it_is_short_long_or_escaped()
    {
        var multibyte = new string('é', 40) + "tail";
        var args = new Dictionary<string, JsonElement>
        {
            ["padded"] = Json("\"   hello   \""),
            ["exactly60"] = Json("\"" + new string('a', 60) + "\""),
            ["sixtyOne"] = Json("\"" + new string('b', 61) + "\""),
            ["accents"] = Json("\"" + multibyte + "\""),
            ["longAccents"] = Json("\"  " + new string('é', 200) + "\""),
            ["escaped"] = Json("\"" + new string('c', 100) + "\\u00e9\\n\""),
        };

        var text = ToolCallLog.FormatArguments(args);

        Assert.Equal(
            "padded=\"hello\" exactly60=\"" + new string('a', 60) + "\" sixtyOne=\"" + new string('b', 60) + "…\" (61 chars) "
            + "accents=\"" + multibyte + "\" longAccents=\"" + new string('é', 60) + "…\" (202 chars) "
            + "escaped=\"" + new string('c', 60) + "…\" (102 chars)",
            text);

        var rest = new Dictionary<string, JsonElement>
        {
            ["emptyText"] = Json("\"\""),
            ["image"] = Json("\"" + new string('A', 300) + "\\/\""),
            ["emptyImage"] = Json("\"\""),
            ["object"] = Json("""{"a":1}"""),
            ["bigObject"] = Json("{\"key\":\"" + new string('x', 100) + "\"}"),
            ["number"] = Json("12345678901234567890"),
            ["blanks"] = Json("\"" + new string(' ', 300) + "\""),
        };

        Assert.Equal("emptyText=\"\" image=<301 chars> emptyImage=\"\" object={\"a\":1} bigObject={…} number=12345678901234567890 blanks=\"\" (300 chars)", ToolCallLog.FormatArguments(rest));
    }

    /// <summary>The line is written after the call, so a value that cannot be read must not turn a change that was made into an error.</summary>
    [Fact]
    public void A_value_that_cannot_be_shown_does_not_stop_the_call()
    {
        var loneSurrogate = new Dictionary<string, JsonElement> { ["content"] = Json("\"\\ud800\"") };

        Assert.ThrowsAny<Exception>(() => ToolCallLog.FormatArguments(loneSurrogate));
        Assert.Equal(" (arguments not shown)", ToolCallLog.ArgumentsOf(loneSurrogate));
    }

    /// <summary>More than 256 blanks used to make the log throw.</summary>
    [Fact]
    public async Task A_change_sent_with_a_long_blank_text_is_reported_and_logged_as_done()
    {
        var logs = new CapturedLogs();
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general");
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/channels/{ChannelId}", channel)
            .On(HttpMethod.Patch, $"/channels/{ChannelId}", channel);
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, logs: logs);

        await CallAsync(server, "save_channel", ("channelId", ChannelId.ToString()), ("topic", new string(' ', 300)));

        var (level, message) = Assert.Single(ToolLines(logs));
        Assert.Equal(LogLevel.Information, level);
        Assert.Contains("topic=\"\" (300 chars) -> ok ", message, StringComparison.Ordinal);
    }

    [Fact]
    public void No_arguments_give_an_empty_string_and_a_huge_list_is_cut()
    {
        Assert.Equal(string.Empty, ToolCallLog.FormatArguments(null));

        var many = Enumerable.Range(0, 100).ToDictionary(i => $"argument{i}", i => Json($"\"value number {i}\""));
        var text = ToolCallLog.FormatArguments(many);

        Assert.True(text.Length <= 401, text.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.EndsWith("…", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_without_arguments_has_no_double_space()
    {
        var logs = new CapturedLogs();
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), DefaultGuild, logs: logs);

        await CallAsync(server, "get_server");

        Assert.StartsWith("get_server read -> ", Assert.Single(ToolLines(logs)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_the_client_cancels_is_logged_as_cancelled_not_as_a_failure()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/channels/{ChannelId}/messages", MessageJson());
        discord.Override = r => r.Method == HttpMethod.Post && r.PathAndQuery.Contains("/messages", StringComparison.Ordinal) ? Limited() : null;
        CapturedLogs logs = new();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, toolCallTimeoutSeconds: 0, logs: logs);

        using CancellationTokenSource cancel = new(TimeSpan.FromSeconds(1.5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await server.Client.CallToolAsync(
            "send_message",
            new Dictionary<string, object?> { ["channelId"] = ChannelId.ToString(), ["content"] = "hello" },
            cancellationToken: cancel.Token));
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        Assert.Contains(ToolLines(logs), l => l.Level == LogLevel.Information && l.Message.Contains("send_message", StringComparison.Ordinal) && l.Message.Contains("cancelled by the client after", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_long_object_argument_is_shortened_in_the_log()
    {
        var discord = new FakeDiscordHandler();
        CapturedLogs logs = new();
        await using var server = await TestMcpServer.StartAsync(discord, DefaultGuild, logs: logs);

        await CallAsync(server, "edit_server", ("welcomeScreen", new Dictionary<string, object?> { ["description"] = new string('x', 100) }));

        Assert.Contains(ToolLines(logs), l => l.Message.Contains("welcomeScreen={…}", StringComparison.Ordinal));
    }

    private static string MessageJson() => FakeDiscordHandler.MessageJson(1, ChannelId, "hello");
}
