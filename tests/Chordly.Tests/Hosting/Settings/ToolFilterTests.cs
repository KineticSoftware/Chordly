using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Hosting.Settings;

public class ToolFilterTests
{
    private static async Task<IReadOnlyList<string>> ToolNamesAsync(TestMcpServer server)
        => [.. (await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(t => t.Name)];

    [Fact]
    public async Task Without_a_filter_every_tool_is_offered()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler());
        Assert.Equal(ExpectedTools.Count, (await ToolNamesAsync(server)).Count);
    }

    [Fact]
    public async Task A_group_list_offers_only_those_groups()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), configure: o => o.Tools.Groups = "messages, Roles");

        var names = await ToolNamesAsync(server);

        Assert.Contains("send_message", names);
        Assert.Contains("save_role", names);
        Assert.DoesNotContain("ban_member", names);
        Assert.DoesNotContain("save_channel", names);
    }

    [Fact]
    public async Task Read_only_mode_offers_only_tools_that_change_nothing()
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), configure: o => o.Tools.ReadOnly = true);

        var tools = await server.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(tools, t => t.Name == "read_messages");
        Assert.DoesNotContain(tools, t => t.Name == "send_message");
        Assert.All(tools, t => Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint == true, t.Name));
    }

    [Fact]
    public async Task A_hidden_tool_cannot_be_called_by_name()
    {
        var discord = new FakeDiscordHandler();
        await using var server = await TestMcpServer.StartAsync(discord, configure: o => o.Tools.ReadOnly = true);

        var (isError, text) = await CallAsync(server, "send_message", ("channelId", ChannelId.ToString()), ("content", "hi"));

        Assert.True(isError);
        Assert.Contains("not enabled", text, StringComparison.Ordinal);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public void An_unknown_group_is_reported_with_the_known_ones()
    {
        var result = new ChordlyOptionsValidator().Validate(null, new ChordlyOptions { Token = "t", Tools = new ToolFilterOptions { Groups = "Messages,Nope" } });
        Assert.True(result.Failed);
        Assert.Contains("'Nope'", result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains("Messages", result.FailureMessage, StringComparison.Ordinal);
    }
}
