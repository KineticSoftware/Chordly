using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>How the parts of a live run take turns at the gateway.</summary>
public class LiveGatewayTests
{
    private static readonly TimeSpan s_between = TimeSpan.FromSeconds(6);

    private readonly ManualTimeProvider _clock = new();

    [Fact]
    public async Task The_first_connection_does_not_wait_and_the_next_one_waits_for_what_is_left()
    {
        using LiveGateway gateway = new(_clock, s_between);
        Assert.Equal(1, await gateway.ConnectAsync(() => Task.FromResult(1)));
        _clock.Advance(TimeSpan.FromSeconds(4));

        var second = gateway.ConnectAsync(() => Task.FromResult(2));
        _clock.Advance(TimeSpan.FromSeconds(1.9));
        Assert.False(second.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(0.2));

        Assert.Equal(2, await second.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_connection_after_a_long_time_does_not_wait()
    {
        using LiveGateway gateway = new(_clock, s_between);
        await gateway.ConnectAsync(() => Task.FromResult(1));
        _clock.Advance(s_between);

        Assert.True(gateway.ConnectAsync(() => Task.FromResult(2)).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Nobody_connects_while_another_part_is_connecting()
    {
        using LiveGateway gateway = new(_clock, TimeSpan.Zero);
        TaskCompletionSource<int> connected = new();
        var started = false;

        var first = gateway.ConnectAsync(() => connected.Task);
        var second = gateway.ConnectAsync(() =>
        {
            started = true;
            return Task.FromResult(2);
        });
        Assert.False(started);
        connected.SetResult(1);

        Assert.Equal(1, await first);
        Assert.Equal(2, await second);
    }

    [Fact]
    public async Task A_connection_that_failed_ends_its_turn_and_still_counts()
    {
        using LiveGateway gateway = new(_clock, s_between);
        await Assert.ThrowsAsync<TimeoutException>(() => gateway.ConnectAsync<int>(() => throw new TimeoutException()));

        var next = gateway.ConnectAsync(() => Task.FromResult(2));
        Assert.False(next.IsCompleted);
        _clock.Advance(s_between);

        Assert.Equal(2, await next.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    }
}
