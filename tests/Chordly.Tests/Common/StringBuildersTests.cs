using Chordly.Common;
using Chordly.Tests.Support;

namespace Chordly.Tests.Common;

/// <summary>The builders every tool shares; how they are kept is tested on <see cref="StringBuilderPool"/>.</summary>
public class StringBuildersTests
{
    // About what a channel search through 1,000 messages answers with.
    private const int LongLength = 250_000;

    // The text is 500,000 bytes; a builder that is not kept adds more than that again. The room above the text is for other
    // tests, which use the same builders at the same time.
    private const int LongBudget = 600_000;

    private static readonly string s_line = new('x', 500);

    [Fact]
    public void A_text_built_inside_another_does_not_mix_with_it()
    {
        var outer = StringBuilders.Rent();
        outer.Append("outer-1;");

        var inner = StringBuilders.Rent();
        inner.Append("inner");

        Assert.Equal("inner", StringBuilders.ToStringAndReturn(inner));
        outer.Append("outer-2");
        Assert.Equal("outer-1;outer-2", StringBuilders.ToStringAndReturn(outer));
    }

    [Fact]
    public void A_long_answer_allocates_only_its_text()
    {
        var bytes = AllocationMeter.PerCall(BuildLongText, calls: 20);

        Assert.True(bytes <= LongBudget, $"a text of {LongLength} characters allocated {bytes} bytes per call");
    }

    [Fact]
    public void A_long_answer_on_a_new_thread_uses_a_builder_that_is_already_there()
    {
        // The runtime ends idle threads, so the first call after a pause runs on a new one. One text each: a second would find
        // what the first left behind, even if every thread had builders of its own.
        var lowest = long.MaxValue;
        for (var i = 0; i < 10; i++)
        {
            var thread = new Thread(() =>
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                BuildLongText();
                lowest = Math.Min(lowest, GC.GetAllocatedBytesForCurrentThread() - before);
            });
            thread.Start();
            thread.Join();
        }

        Assert.True(lowest <= LongBudget, $"a text of {LongLength} characters on a new thread allocated {lowest} bytes");
    }

    private static void BuildLongText()
    {
        var sb = StringBuilders.Rent();
        while (sb.Length < LongLength)
        {
            sb.Append(s_line);
        }

        _ = StringBuilders.ToStringAndReturn(sb);
    }
}
