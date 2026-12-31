using System.Net;
using System.Text.Json.Nodes;
using Chordly.Common;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>What a live run remembers of the limits Discord names in its answers.</summary>
public class LiveLimitsTests
{
    [Fact]
    public async Task It_knows_what_is_left_after_the_last_request_of_a_kind()
    {
        var left = 9;
        using LiveLimits limits = new(new FakeDiscordHandler { Override = _ => Answer((left--).ToString()) });
        Assert.Null(limits.Left(HttpMethod.Patch, "/widget"));

        await SendAsync(limits, HttpMethod.Patch);
        await SendAsync(limits, HttpMethod.Patch);

        Assert.Equal(8, limits.Left(HttpMethod.Patch, "/widget"));
        Assert.Null(limits.Left(HttpMethod.Get, "/widget"));
    }

    [Fact]
    public async Task An_answer_that_names_no_limit_says_nothing()
    {
        using LiveLimits limits = new(new FakeDiscordHandler { Override = _ => Answer(null) });

        await SendAsync(limits, HttpMethod.Patch);

        Assert.Null(limits.Left(HttpMethod.Patch, "/widget"));
    }

    [Theory]
    [InlineData("119.9", 1)]
    [InlineData("86400", 2)]
    public async Task The_library_waits_for_a_short_limit_and_does_not_learn_of_a_long_one(string resetAfter, int requests)
    {
        var fake = new FakeDiscordHandler { Override = _ => Limited(HttpStatusCode.OK, resetAfter) };
        using var rest = LiveBot.CreateClient(FakeDiscordHandler.Token, new LiveLimits(fake));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await EditAsync(rest, stop.Token);

        var second = EditAsync(rest, stop.Token);
        if (requests == 1)
        {
            Assert.False(second.IsCompleted); // it waits, and nothing in the made-up Discord does
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        }
        else
        {
            await second;
        }

        Assert.Equal(requests, fake.Requests.Count);
    }

    [Theory]
    [InlineData("0", "86400")]
    [InlineData("86400", "0.5")]
    public async Task A_request_that_a_long_limit_refuses_fails_at_once_and_names_no_id(string retryAfter, string resetAfter)
    {
        var fake = new FakeDiscordHandler { Override = _ => Limited(HttpStatusCode.TooManyRequests, resetAfter, retryAfter) };
        using var rest = LiveBot.CreateClient(FakeDiscordHandler.Token, new LiveLimits(fake));

        var refused = await Assert.ThrowsAsync<RestRateLimitedException>(() => EditAsync(rest, TestContext.Current.CancellationToken));

        Assert.Equal(86_400_000, refused.ResetAfter);
        Assert.DoesNotContain("1234", refused.Message, StringComparison.Ordinal);
        Assert.True(LiveStop.IsFailedRequest(refused));
        Assert.Single(fake.Requests);
    }

    [Theory]
    [InlineData("/api/v10/guilds/1/roles/2", "guilds, roles")]
    [InlineData("/api/v10/guilds/1", "guilds")]
    [InlineData("/api/v10/webhooks/1/secret/messages/2", "webhooks")]
    [InlineData("/api/v10/invites/code", "invites")]
    [InlineData("/", "?")]
    public void What_a_request_was_about_is_named_without_ids_and_secrets(string path, string named) => Assert.Equal(named, LiveLimits.Named(path));

    [Fact]
    public async Task A_request_that_a_short_limit_refuses_is_made_again()
    {
        var tries = 0;
        var fake = new FakeDiscordHandler { Override = _ => ++tries == 1 ? Limited(HttpStatusCode.TooManyRequests, "0.01", "0") : Answer(null) };
        using var rest = LiveBot.CreateClient(FakeDiscordHandler.Token, new LiveLimits(fake));

        await EditAsync(rest, TestContext.Current.CancellationToken);

        Assert.Equal(2, tries);
    }

    private static Task<JsonNode?> EditAsync(RestClient rest, CancellationToken cancellationToken)
        => RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{1234}/roles/{1234}", [], null, cancellationToken);

    /// <summary>An answer that says no request is left.</summary>
    private static HttpResponseMessage Limited(HttpStatusCode status, string resetAfter, string? retryAfter = null)
    {
        HttpResponseMessage answer = new(status) { Content = new StringContent("{}") };
        foreach (var (name, value) in new[] { ("Bucket", "edits"), ("Limit", "1000"), ("Remaining", "0"), ("Reset-After", resetAfter), ("Reset", "0") })
        {
            answer.Headers.Add("X-RateLimit-" + name, value);
        }

        if (retryAfter is not null)
        {
            answer.Headers.Add("X-RateLimit-Scope", "user");
            answer.Headers.Add("Retry-After", retryAfter);
        }

        return answer;
    }

    private static HttpResponseMessage Answer(string? left)
    {
        HttpResponseMessage answer = new(HttpStatusCode.OK) { Content = new StringContent("{}") };
        if (left is not null)
        {
            answer.Headers.Add("X-RateLimit-Remaining", left);
        }

        return answer;
    }

    private static async Task SendAsync(LiveLimits limits, HttpMethod method)
    {
        using HttpRequestMessage request = new(method, "https://discord.com/api/v10/guilds/1/widget");
        using var answer = await limits.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
