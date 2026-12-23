using System.Text;
using Chordly.Common;

namespace Chordly.Tests.Common;

/// <summary>List text helpers.</summary>
public class ListTextTests
{
    [Fact]
    public void A_list_number_is_written_as_plain_digits()
        => Assert.Equal("5", ListText.Number(5));

    [Fact]
    public void A_list_can_be_added_to_text_that_is_already_there()
    {
        var sb = new StringBuilder("Before.\n");

        ListText.Append(sb, "things", 2, ["a", "b"], static (builder, item) => builder.Append(item));

        Assert.Equal("Before.\nRetrieved 2 things:\na\nb", sb.ToString());
        Assert.Equal("Retrieved 2 things:\na\nb", ListText.Build("things", 2, ["a", "b"], static (builder, item) => builder.Append(item)));
    }
}
