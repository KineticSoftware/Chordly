using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Support;

internal static class McpTestHelpers
{
    public const ulong GuildId = 444444444444444444;
    public const ulong ChannelId = 333333333333333333;

    public static string Text(CallToolResult result)
        => string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    /// <summary>Calls a tool and returns whether it failed, with its text.</summary>
    public static async Task<(bool IsError, string Text)> CallAsync(TestMcpServer server, string tool, params (string Key, object? Value)[] args)
    {
        var result = await server.Client.CallToolAsync(
            tool, args.ToDictionary(a => a.Key, a => a.Value), cancellationToken: TestContext.Current.CancellationToken);
        return (result.IsError == true, Text(result));
    }
}
