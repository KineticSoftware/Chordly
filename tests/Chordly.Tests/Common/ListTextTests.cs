using Chordly.Common;

namespace Chordly.Tests.Common;

/// <summary>List text helpers.</summary>
public class ListTextTests
{
    [Fact]
    public void A_list_number_is_written_as_plain_digits()
        => Assert.Equal("5", ListText.Number(5));
}
