namespace Chordly.Tests.Live;

public class LiveStopTests
{
    [Fact]
    public async Task Putting_back_does_not_stop_with_the_test_and_what_follows_does()
    {
        CancellationToken before = LiveStop.Token, during = default, deeper = default;

        await LiveStop.PutBackAsync(async () =>
        {
            during = LiveStop.Token;
            await Task.Yield();
            deeper = await InnerAsync();
        });

        Assert.Equal(TestContext.Current.CancellationToken, before);
        Assert.Equal((CancellationToken.None, CancellationToken.None), (during, deeper));
        Assert.Equal(before, LiveStop.Token);

        static async Task<CancellationToken> InnerAsync()
        {
            await Task.Yield();
            return LiveStop.Token;
        }
    }

    [Fact]
    public async Task What_follows_a_failed_putting_back_stops_with_the_test()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => LiveStop.PutBackAsync(() => throw new HttpRequestException("no")));

        Assert.Equal(TestContext.Current.CancellationToken, LiveStop.Token);
    }

    [Fact]
    public void A_request_that_was_not_answered_in_time_is_a_failed_one()
    {
        Assert.True(LiveStop.IsFailedRequest(new TaskCanceledException()));
        Assert.True(LiveStop.IsFailedRequest(new HttpRequestException("no")));
        Assert.False(LiveStop.IsFailedRequest(new InvalidOperationException()));
    }

    [Fact]
    public async Task A_cancelled_test_stops_the_run_and_not_what_it_puts_back()
    {
        var run = LiveStop.IsFailedRequest(new TaskCanceledException());
        TestContext.Current.CancelCurrentTest();

        Assert.Equal((true, false), (run, LiveStop.IsFailedRequest(new TaskCanceledException())));
        await LiveStop.PutBackAsync(() =>
        {
            Assert.True(LiveStop.IsFailedRequest(new TaskCanceledException()));
            return Task.CompletedTask;
        });
    }
}
