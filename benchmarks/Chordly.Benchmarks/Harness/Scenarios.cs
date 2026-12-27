using System.Text;

namespace Chordly.Benchmarks.Harness;

/// <summary>The requests an MCP client sends, one per scenario, as the bytes that go on the wire.</summary>
internal static class Scenarios
{
    /// <summary>Answered by the MCP library alone: the cost of the protocol, with no tool call.</summary>
    public const string Ping = "ping";

    private static readonly Dictionary<string, string> Requests = new(StringComparer.Ordinal)
    {
        [Ping] = """{"jsonrpc":"2.0","id":7,"method":"ping"}""",
        ["send_message"] = Call("send_message", $$"""{"channelId":"{{Fixtures.ChannelId}}","content":"hello there, this is a message of moderate length"}"""),
        ["edit_message"] = Call("edit_message", $$"""{"channelId":"{{Fixtures.ChannelId}}","messageId":"{{Fixtures.MessageId}}","content":"hello there, this is the corrected text"}"""),
        ["add_reaction"] = Call("add_reaction", $$"""{"channelId":"{{Fixtures.ChannelId}}","messageId":"{{Fixtures.MessageId}}","emoji":"\u2705"}"""),
        ["read_messages_10"] = Call("read_messages", $$"""{"channelId":"{{Fixtures.ChannelId}}","count":10}"""),
        ["read_messages_100"] = Call("read_messages", $$"""{"channelId":"{{Fixtures.ChannelId}}","count":100}"""),
        ["get_server"] = Call("get_server", "{}"),
        ["get_channel"] = Call("get_channel", $$"""{"channelId":"{{Fixtures.ChannelId}}"}"""),
        ["list_channels_100"] = Call("list_channels", "{}"),
        ["list_roles_50"] = Call("list_roles", "{}"),
        ["get_members_100"] = Call("get_members", """{"limit":100}"""),
        ["search_channel_500"] = Call("search_messages", $$"""{"channelId":"{{Fixtures.ChannelId}}","searchText":"green","limit":500}"""),
        ["search_server_25"] = Call("search_messages", """{"searchText":"green"}"""),
    };

    public static IEnumerable<string> Names => Requests.Keys;

    /// <summary>One newline-terminated JSON-RPC message.</summary>
    public static byte[] Line(string scenario) => Encoding.UTF8.GetBytes(Requests[scenario] + "\n");

    public static byte[] Body(string scenario) => Encoding.UTF8.GetBytes(Requests[scenario]);

    private static string Call(string tool, string arguments)
        => $$$"""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""";
}
