namespace Chordly.Tests.Support;

public class AllocationMeterTests
{
    [Fact]
    public void Work_that_allocates_nothing_measures_zero()
    {
        var total = 0;

        Assert.Equal(0, AllocationMeter.PerCall(() => total++));
        Assert.Equal(0, AllocationMeter.PerHotCall(() => total++));
    }

    [Fact]
    public void What_every_call_allocates_is_counted()
    {
        byte[]? last = null;

        var bytes = AllocationMeter.PerCall(() => last = new byte[1000]);

        Assert.InRange(bytes, 1000, 1100);
        Assert.NotNull(last);
    }

    [Fact]
    public void A_one_off_cost_in_a_single_round_is_left_out()
    {
        var calls = 0;
        byte[]? once = null;

        // Call 1 is the warm-up, so call 2 is the first one measured.
        var bytes = AllocationMeter.PerCall(() =>
        {
            if (++calls == 2)
            {
                once = new byte[1_000_000];
            }
        });

        Assert.Equal(0, bytes);
        Assert.NotNull(once);
    }

    [Fact]
    public void The_warm_up_comes_before_five_rounds_of_calls()
    {
        var calls = 0;

        AllocationMeter.CheapestRound(() => calls++, calls: 10, warmUp: 3);

        Assert.Equal(3 + (5 * 10), calls);
    }

    [Fact]
    public void The_cheapest_round_is_the_total_of_its_calls()
    {
        byte[]? last = null;

        var bytes = AllocationMeter.CheapestRound(() => last = new byte[1000], calls: 10, warmUp: 1);

        Assert.InRange(bytes, 10_000, 11_000);
        Assert.NotNull(last);
    }
}
