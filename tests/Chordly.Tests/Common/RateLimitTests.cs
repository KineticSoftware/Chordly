using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net;
using System.Text;
using Chordly.Configuration;
using Chordly.Hosting.Filters;
using Chordly.Hosting.Settings;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Common;

/// <summary>Behaviour on HTTP 429 (FINDINGS F-042, F-017). Live Discord rate-limit behaviour was observed separately.</summary>
public class RateLimitTests
{
    private static string Messages => $"/channels/{ChannelId}/messages";

    private static bool IsSend(FakeDiscordHandler.Recorded r) => r.Method == HttpMethod.Post && r.PathAndQuery.StartsWith(Messages, StringComparison.Ordinal);

    /// <summary>What Discord sends on a normal rate limit: status 429, the scope header and Retry-After.</summary>
    private static HttpResponseMessage RateLimited(string scope, TimeSpan retryAfter)
    {
        HttpResponseMessage response = new(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"message":"You are being rate limited.","retry_after":0.0,"global":false}""", Encoding.UTF8, "application/json"),
        };
        response.Headers.Add("X-RateLimit-Scope", scope);
        response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAfter);
        return response;
    }

    private static FakeDiscordHandler SendOk()
        => new FakeDiscordHandler().On(HttpMethod.Post, Messages, FakeDiscordHandler.MessageJson(999, ChannelId, "hello"))
            .On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general"));

    [Fact]
    public async Task A_rate_limited_call_is_retried_and_the_caller_never_sees_the_429()
    {
        var discord = SendOk();
        var limited = 0;
        discord.Override = r => IsSend(r) && limited++ < 2 ? RateLimited("user", TimeSpan.Zero) : null;
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hello"));

        Assert.False(isError, text);
        Assert.Equal(3, discord.Requests.Count(IsSend));
    }

    [Fact]
    public async Task A_global_rate_limit_is_also_retried()
    {
        var discord = SendOk();
        var limited = 0;
        discord.Override = r => IsSend(r) && limited++ < 1 ? RateLimited("global", TimeSpan.Zero) : null;
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hello"));

        Assert.False(isError, text);
        Assert.Equal(2, discord.Requests.Count(IsSend));
    }

    [Fact]
    public async Task A_persistent_rate_limit_ends_in_a_retryable_error_at_the_time_limit()
    {
        var discord = SendOk();
        discord.Override = r => IsSend(r) ? RateLimited("user", TimeSpan.FromSeconds(1)) : null;
        await using var server = await TestMcpServer.StartAsync(discord, toolCallTimeoutSeconds: 1);

        var clock = Stopwatch.StartNew();
        var (isError, text) = await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hello"));
        clock.Stop();

        Assert.True(isError);
        Assert.Contains("rate limited", text, StringComparison.Ordinal);
        Assert.Contains("Try again shortly", text, StringComparison.Ordinal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"the call took {clock.Elapsed}");

        // The retry loop is really stopped, not left running in the background.
        var seen = discord.Requests.Count;
        await Task.Delay(TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);
        Assert.Equal(seen, discord.Requests.Count);
    }

    [Fact]
    public async Task Client_cancellation_stops_the_retry_loop_when_there_is_no_time_limit()
    {
        var discord = SendOk();
        discord.Override = r => IsSend(r) ? RateLimited("user", TimeSpan.FromSeconds(1)) : null;
        await using var server = await TestMcpServer.StartAsync(discord, toolCallTimeoutSeconds: 0);

        using CancellationTokenSource cancel = new(TimeSpan.FromSeconds(1.5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await server.Client.CallToolAsync(
            "send_message",
            new Dictionary<string, object?> { ["channelId"] = ChannelId.ToString(), ["content"] = "hello" },
            cancellationToken: cancel.Token));

        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        var seen = discord.Requests.Count;
        await Task.Delay(TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);
        Assert.Equal(seen, discord.Requests.Count);
    }

    [Fact]
    public async Task A_429_without_rate_limit_headers_is_one_attempt_with_a_clear_error()
    {
        // Seen with Cloudflare blocks: a 429 with a plain body and no X-RateLimit-Scope. NetCord does not treat it as a rate limit.
        var discord = SendOk();
        discord.Override = r => IsSend(r)
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("Too many requests", Encoding.UTF8, "text/plain") }
            : null;
        await using var server = await TestMcpServer.StartAsync(discord);

        var (isError, text) = await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hello"));

        Assert.True(isError);
        Assert.Contains("429", text, StringComparison.Ordinal);
        Assert.Contains("Rate limited by Discord", text, StringComparison.Ordinal);
        Assert.Single(discord.Requests, IsSend);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(120, true)]
    [InlineData(3600, true)]
    [InlineData(3601, false)]
    public void The_time_limit_is_validated(int seconds, bool valid)
    {
        var result = new ChordlyOptionsValidator().Validate(null, new ChordlyOptions { Token = "x", ToolCallTimeoutSeconds = seconds });

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public void The_time_limit_defaults_to_two_minutes()
    {
        Assert.Equal(120, new ChordlyOptions().ToolCallTimeoutSeconds);
        Assert.Equal(120, CallLimits.DefaultSeconds);
    }
}
