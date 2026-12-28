using System.Text.Json;
using Chordly.Members;

namespace Chordly.Tests.Members;

public class MemberSummaryTests
{
    [Fact]
    public void Every_field_is_read_with_its_escapes_resolved()
    {
        var member = JsonElement.Parse("""{"nick":"D\u00e9","roles":[],"user":{"id":"5","username":"dana","global_name":"Dana \"D\"","bot":true}}""");

        Assert.Equal(new(new(5), "dana", "Dana \"D\"", "Dé", IsBot: true), MemberSummary.Read(member));
    }

    [Theory]
    [InlineData("""{"user":{"id":"5","username":"dana"}}""")]
    [InlineData("""{"nick":null,"user":{"id":"5","username":"dana","global_name":null,"bot":false}}""")]
    public void Names_that_are_missing_or_null_are_null_and_an_account_is_no_bot_unless_said(string json)
        => Assert.Equal(new(new(5), "dana", null, null, IsBot: false), MemberSummary.Read(JsonElement.Parse(json)));
}
