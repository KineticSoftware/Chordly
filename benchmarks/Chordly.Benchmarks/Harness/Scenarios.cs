using System.Text;

namespace Chordly.Benchmarks.Harness;

/// <summary>The requests an MCP client sends, one per scenario, as the bytes that go on the wire.</summary>
internal static class Scenarios
{
    /// <summary>Answered by the MCP library alone: the cost of the protocol, with no tool call.</summary>
    public const string Ping = "ping";

    public const string ListRoles = "list_roles_150";
    public const string ReadMessages = "read_messages_100";

    /// <summary>For calls of a megabyte and more: what varies between two of them is too little to show, and 100 a round take long.</summary>
    private const int LargeCalls = 20;

    private static readonly Dictionary<string, Scenario> All = new(StringComparer.Ordinal)
    {
        [Ping] = new("""{"jsonrpc":"2.0","id":7,"method":"ping"}""", []),
        ["send_message"] = Call("send_message", $$"""{"channelId":"{{Fixtures.ChannelId}}","content":"hello there, this is a message of moderate length"}""", $"/{Fixtures.GuildId}/{Fixtures.ChannelId}/{Fixtures.MessageId}"),
        ["edit_message"] = Call("edit_message", $$"""{"channelId":"{{Fixtures.ChannelId}}","messageId":"{{Fixtures.MessageId}}","content":"hello there, this is the corrected text"}""", $"Message edited successfully (ID: {Fixtures.MessageId})"),
        ["add_reaction"] = Call("add_reaction", $$"""{"channelId":"{{Fixtures.ChannelId}}","messageId":"{{Fixtures.MessageId}}","emoji":"\u2705"}""", $"to message {Fixtures.MessageId}"),
        ["read_messages_10"] = Call("read_messages", $$"""{"channelId":"{{Fixtures.ChannelId}}","count":10}""", "Retrieved 10 messages"),
        [ReadMessages] = Call("read_messages", $$"""{"channelId":"{{Fixtures.ChannelId}}","count":100}""", "Retrieved 100 messages"),
        ["get_server"] = Call("get_server", "{}", $"Members: {MemberFixtures.Total}") with { Calls = LargeCalls },
        ["get_channel"] = Call("get_channel", $$"""{"channelId":"{{Fixtures.ChannelId}}"}""", $"Permission overwrites ({ChannelFixtures.MaxOverwrites})"),
        ["list_channels_500"] = Call("list_channels", "{}", "Retrieved 500 channels") with { Calls = LargeCalls },
        [ListRoles] = Call("list_roles", "{}", "Retrieved 150 roles"),
        ["get_members_100"] = Call("get_members", """{"limit":100}""", "Retrieved 100 members"),
        ["get_members_1000"] = Call("get_members", """{"limit":1000}""", "Retrieved 1000 members") with { Calls = LargeCalls },

        // The most members one call scans, in 20 requests: about 19 MB, so a few calls are enough.
        ["get_members_by_role"] = Call("get_members", $$"""{"roleId":"{{RoleFixtures.Scanned}}","limit":1000}""", $"Stopped after scanning 20000 members (up to ID {MemberFixtures.Id(19_999)})") with { Calls = 3 },
        ["search_channel_500"] = Call("search_messages", $$"""{"channelId":"{{Fixtures.ChannelId}}","searchText":"{{MessageFixtures.Searched}}","limit":500}""", Matching(500)) with { Calls = LargeCalls },
        ["search_channel_1000"] = Call("search_messages", $$"""{"channelId":"{{Fixtures.ChannelId}}","searchText":"{{MessageFixtures.Searched}}","limit":1000}""", Matching(1000)) with { Calls = LargeCalls },
        ["search_server_25"] = Call("search_messages", $$"""{"searchText":"{{MessageFixtures.Searched}}"}""", "Found 25 messages (Discord counts 10000 in all)"),
        ["search_server_100"] = Call("search_messages", $$"""{"searchText":"{{MessageFixtures.Searched}}","limit":100}""", "Found 100 messages (Discord counts 10000 in all)", $"(ID: {MessageFixtures.HitId(99)})") with { Calls = LargeCalls },
    };

    public static IEnumerable<string> Names => All.Keys;

    /// <summary>One newline-terminated JSON-RPC message.</summary>
    public static byte[] Line(string scenario) => Encoding.UTF8.GetBytes(All[scenario].Request + "\n");

    public static byte[] Body(string scenario) => Encoding.UTF8.GetBytes(All[scenario].Request);

    /// <summary>How many calls make one round of a measurement.</summary>
    public static int Calls(string scenario) => All[scenario].Calls;

    /// <summary>Checks an answer, so that a broken scenario is not measured as if it were fast.</summary>
    /// <param name="scenario">The scenario's name.</param>
    /// <param name="answer">What the server answered.</param>
    /// <returns>The answer.</returns>
    public static string Checked(string scenario, string answer)
    {
        if (!answer.Contains("\"result\"", StringComparison.Ordinal) || answer.Contains("\"isError\":true", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{scenario} failed: {Start(answer)}");
        }

        foreach (var text in All[scenario].Shows)
        {
            if (!answer.Contains(text, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{scenario} should answer with '{text}', but gave: {Start(answer)}");
            }
        }

        return answer;
    }

    /// <summary>What a channel search says after reading that many messages; one page read again and again gives another count.</summary>
    private static string Matching(int scanned)
        => $"Found {Enumerable.Range(0, scanned).Count(MessageFixtures.Matches)} matching messages (scanned {scanned})";

    private static string Start(string answer) => answer[..Math.Min(answer.Length, 2_000)];

    private static Scenario Call(string tool, string arguments, params string[] shows)
        => new($$$"""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""", shows);

    /// <summary>One scenario.</summary>
    /// <param name="Request">The JSON-RPC message.</param>
    /// <param name="Shows">Texts of the right answer. For a list they show its size, and for one of several pages also something of the last page: a short or repeated page looks like a fast one.</param>
    /// <param name="Calls">How many calls make one round of a measurement. Fewer for a call so large that its small change between calls no longer shows.</param>
    private sealed record Scenario(string Request, string[] Shows, int Calls = 100);
}
