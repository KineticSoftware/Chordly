using System.Net;
using Chordly.Tests.Support;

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
