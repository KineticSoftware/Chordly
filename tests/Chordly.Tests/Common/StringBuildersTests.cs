using Chordly.Common;
using Chordly.Tests.Support;

namespace Chordly.Tests.Common;

/// <summary>The builders every tool shares; how they are kept is tested on <see cref="StringBuilderPool"/>.</summary>
public class StringBuildersTests
{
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
    public void The_longest_answers_allocate_only_their_text()
    {
        // About what a channel search through 1,000 messages answers with.
        const int length = 250_000;
        var line = new string('x', 500);

        var bytes = AllocationMeter.PerCall(
            () =>
            {
                var sb = StringBuilders.Rent();
                while (sb.Length < length)
                {
                    sb.Append(line);
                }

                _ = StringBuilders.ToStringAndReturn(sb);
            },
            calls: 20);

        // The text is 500,000 bytes; a builder that is not kept adds more than that again. The room above the text is for other
        // tests, which use the same builders at the same time.
        Assert.True(bytes <= 600_000, $"a text of {length} characters allocated {bytes} bytes per call");
    }
}
