using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Presence;

namespace Chordly.Tests.Presence;

public class MoodGateTests
{
    private static readonly long Start = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>The timestamp <paramref name="seconds"/> after the start.</summary>
    private static long At(double seconds) => Start + (long)(seconds * System.Diagnostics.Stopwatch.Frequency);

    private static MoodGate Gate(int holdSeconds = 30) => new(TimeSpan.FromSeconds(holdSeconds), Start);

    [Fact]
    public void The_same_kind_is_never_sent_again()
        => Assert.False(Gate().MaySend(ActivityKind.Idle, At(100)));

    [Fact]
    public void Nothing_is_sent_closer_than_the_minimum_gap_even_with_no_hold()
    {
        var gate = Gate(0);

        Assert.False(gate.MaySend(ActivityKind.Read, At(4.9)));
        Assert.True(gate.MaySend(ActivityKind.Read, At(5)));
        gate.Sent(ActivityKind.Read, At(5));
        Assert.False(gate.MaySend(ActivityKind.Write, At(9.9)));
        Assert.True(gate.MaySend(ActivityKind.Write, At(10)));
    }

    [Fact]
    public void The_first_change_after_start_up_is_not_held()
    {
        var gate = Gate(30);

        Assert.False(gate.MaySend(ActivityKind.Read, At(3)));
        Assert.True(gate.MaySend(ActivityKind.Read, At(5)));
    }

    [Fact]
    public void A_shown_mood_is_held_before_a_different_kind_replaces_it()
    {
        var gate = Gate(30);
        gate.Sent(ActivityKind.Read, At(10));

        Assert.False(gate.MaySend(ActivityKind.Write, At(15)));
        Assert.False(gate.MaySend(ActivityKind.Idle, At(39.9)));
        Assert.True(gate.MaySend(ActivityKind.Write, At(40)));
        Assert.True(gate.MaySend(ActivityKind.Idle, At(40)));
    }

    [Fact]
    public void An_agent_alternating_reads_and_writes_changes_the_status_once_per_hold()
    {
        var gate = Gate(30);
        var sent = new List<(int Second, ActivityKind Kind)>();

        for (var second = 0; second <= 120; second++)
        {
            var wanted = second % 2 == 0 ? ActivityKind.Read : ActivityKind.Write;
            if (gate.MaySend(wanted, At(second)))
            {
                gate.Sent(wanted, At(second));
                sent.Add((second, wanted));
            }
        }

        // The first change comes after the 5-second gap. After that a change is sent no sooner than 30 seconds later, and only when the
        // wanted kind differs from the one shown (at second 35 the agent wants Write again, which is already shown, so it waits for 36).
        Assert.Equal([5, 36, 67, 98], sent.Select(s => s.Second));
        Assert.All(sent.Zip(sent.Skip(1)), pair => Assert.True(pair.Second.Second - pair.First.Second >= 30));
        Assert.All(sent.Zip(sent.Skip(1)), pair => Assert.NotEqual(pair.First.Kind, pair.Second.Kind));
    }

    [Fact]
    public void A_destructive_call_replaces_a_held_mood_as_soon_as_the_gap_allows()
    {
        var gate = Gate(30);
        gate.Sent(ActivityKind.Read, At(10));

        Assert.False(gate.MaySend(ActivityKind.Destructive, At(14.9)));
        Assert.True(gate.MaySend(ActivityKind.Destructive, At(15)));
    }

    [Fact]
    public void After_a_destructive_mood_the_hold_applies_again_and_it_is_not_resent()
    {
        var gate = Gate(30);
        gate.Sent(ActivityKind.Destructive, At(10));

        Assert.False(gate.MaySend(ActivityKind.Destructive, At(100)));
        Assert.False(gate.MaySend(ActivityKind.Idle, At(39)));
        Assert.True(gate.MaySend(ActivityKind.Idle, At(40)));
    }

    [Fact]
    public void A_hold_of_zero_keeps_only_the_minimum_gap()
    {
        var gate = Gate(0);
        gate.Sent(ActivityKind.Read, At(10));

        Assert.True(gate.MaySend(ActivityKind.Write, At(15)));
    }

    [Fact]
    public void A_hold_shorter_than_the_minimum_gap_still_keeps_the_gap()
    {
        var gate = Gate(2);
        gate.Sent(ActivityKind.Read, At(10));

        Assert.False(gate.MaySend(ActivityKind.Write, At(12)));
        Assert.True(gate.MaySend(ActivityKind.Write, At(15)));
    }

    [Fact]
    public void The_defaults_are_thirty_seconds_of_hold_five_of_gap_and_twenty_of_linger()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), MoodGate.DefaultHold);
        Assert.Equal(TimeSpan.FromSeconds(5), MoodGate.MinimumGap);
        Assert.Equal(TimeSpan.FromSeconds(20), PresenceActivity.Linger);
        Assert.Equal((int)MoodGate.DefaultHold.TotalSeconds, new PresenceOptions().HoldSeconds);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(3600, true)]
    [InlineData(-1, false)]
    [InlineData(3601, false)]
    public void The_hold_setting_must_be_between_zero_and_an_hour(int seconds, bool valid)
    {
        var result = new ChordlyOptionsValidator().Validate(null, new ChordlyOptions { Token = "t", Presence = new PresenceOptions { HoldSeconds = seconds } });

        Assert.Equal(valid, result.Succeeded);
        if (!valid)
        {
            Assert.Contains("CHORDLY_PRESENCE_HOLD_SECONDS", result.FailureMessage, StringComparison.Ordinal);
        }
    }
}
