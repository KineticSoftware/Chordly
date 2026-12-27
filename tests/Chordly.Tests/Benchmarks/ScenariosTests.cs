using Chordly.Benchmarks.Harness;

namespace Chordly.Tests.Benchmarks;

public class ScenariosTests
{
    private static readonly string s_scan = $"Stopped after scanning 20000 members (up to ID {MemberFixtures.Id(19_999)})";

    [Fact]
    public void The_right_answer_passes()
    {
        var answer = "{\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"" + s_scan + "\"}]}}";

        Assert.Same(answer, Scenarios.Checked("get_members_by_role", answer));
    }

    [Theory]
    [InlineData("""{"result":{"content":[],"isError":true}}""", "get_members_by_role failed")]
    [InlineData("""{"error":{"code":-32602}}""", "get_members_by_role failed")]
    [InlineData("""{"result":{"content":[{"text":"Stopped after scanning 20000 members (up to ID 5)"}]}}""", "get_members_by_role should answer with")]
    public void An_error_or_the_wrong_pages_do_not_pass(string answer, string why)
        => Assert.StartsWith(why, Assert.Throws<InvalidOperationException>(() => Scenarios.Checked("get_members_by_role", answer)).Message, StringComparison.Ordinal);

    [Fact]
    public void Every_text_a_scenario_expects_has_to_be_there()
        => Assert.Throws<InvalidOperationException>(() => Scenarios.Checked("search_server_100", """{"result":"Found 100 messages (Discord counts 10000 in all)"}"""));

    [Fact]
    public void Every_scenario_is_one_line_on_the_wire()
        => Assert.All(Scenarios.Names, name => Assert.Equal(1, Scenarios.Line(name).Count((byte)'\n')));
}
