using System.ComponentModel;
using System.Text.Json;
using Chordly.Hosting.Filters;
using Chordly.Tests.Support;
using ModelContextProtocol.Server;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Hosting.Filters;

/// <summary>The message for an argument that is missing or of the wrong JSON type.</summary>
public class ArgumentBindingTests
{
    private static async Task<(bool IsError, string Text, int Requests)> Call(string tool, params (string Key, object? Value)[] args)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), GuildId.ToString());
        var (isError, text) = await CallAsync(server, tool, args);
        return (isError, text, server.Discord.Requests.Count);
    }

    [Fact]
    public async Task A_string_for_a_number_names_the_argument_and_the_type()
    {
        var (isError, text, requests) = await Call("save_role", ("color", "#5865F2"));

        Assert.True(isError);
        Assert.Equal(
            "An error occurred invoking 'save_role': The argument 'color' must be an integer, but a string was sent, so the tool was not run. " +
            "Correct it and call the tool again. 'color': Color value as integer (e.g., 16711680 for red)",
            text);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task A_boolean_for_a_string_names_the_argument_and_the_type()
    {
        var (isError, text, requests) = await Call("list_threads", ("search", true));

        Assert.True(isError);
        Assert.Contains("The argument 'search' must be a string, but a boolean was sent", text, StringComparison.Ordinal);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task An_array_for_a_string_names_the_argument_and_the_type_without_repeating_the_value()
    {
        var (isError, text, requests) = await Call("edit_invite_targets", ("inviteCode", "abc"), ("addUserIds", new[] { "123456789012345678" }));

        Assert.True(isError);
        Assert.Contains("The argument 'addUserIds' must be a string, but an array was sent", text, StringComparison.Ordinal);
        Assert.Contains("Comma-separated user IDs", text, StringComparison.Ordinal);
        Assert.DoesNotContain("123456789012345678", text, StringComparison.Ordinal);
        Assert.Equal(0, requests);
    }

    [Theory]
    [InlineData("save_role", "hoist", "\"yes\"", "'hoist' must be a boolean (true or false), but a string was sent")]
    [InlineData("save_role", "color", "1.5", "'color' must be a whole number that is not too large")]
    [InlineData("save_role", "color", "99999999999", "'color' must be a whole number that is not too large")]
    [InlineData("list_threads", "limit", "null", "'limit' must be an integer, but null was sent")]
    [InlineData("delete_message", "messageIds", "\"1,2\"", "'messageIds' must be an array of strings, but a string was sent")]
    [InlineData("delete_message", "messageIds", "[\"1\",2]", "'messageIds[1]' must be a string, but a number was sent")]
    [InlineData("send_message", "poll", "\"Lunch?\"", "'poll' must be an object, but a string was sent")]
    [InlineData("send_message", "poll", """{"question":"Lunch?","answers":"yes,no"}""", "'poll.answers' must be an array of strings, but a string was sent")]
    [InlineData("reorder_roles", "moves", """[{"roleId":"1","position":"top"}]""", "'moves[0].position' must be an integer, but a string was sent")]
    [InlineData("send_message", "poll", """{"answers":["yes","no"]}""", "'poll.question' is required but was not sent")]
    [InlineData("send_message", "embed", """{"Fields":[{"name":"n"}]}""", "'embed.fields[0].value' is required but was not sent")]
    [InlineData("send_message", "poll", """{"question":"Lunch?","Answers":"yes,no"}""", "'poll.answers' must be an array of strings, but a string was sent")]
    public async Task The_fault_is_pointed_at(string tool, string argument, string json, string expected)
    {
        using var value = JsonDocument.Parse(json);

        var (isError, text, requests) = await Call(tool, (argument, value.RootElement));

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Equal(0, requests);
    }

    [Theory]
    [InlineData("edit_invite_targets", "inviteCode")]
    [InlineData("reorder_roles", "moves")]
    [InlineData("reorder_channels", "moves")]
    public async Task A_missing_required_argument_is_named(string tool, string argument)
    {
        var (isError, text, requests) = await Call(tool);

        Assert.True(isError);
        Assert.Contains($"The argument '{argument}' is required but was not sent, so the tool was not run. Add it and call the tool again.", text, StringComparison.Ordinal);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task A_required_argument_spelled_another_way_counts_as_missing()
    {
        var (isError, text, requests) = await Call("edit_invite_targets", ("InviteCode", "abc"));

        Assert.True(isError);
        Assert.Contains("'inviteCode' is required but was not sent", text, StringComparison.Ordinal);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task The_first_fault_in_the_order_the_arguments_are_read_is_the_one_named()
    {
        var (isError, text, _) = await Call("edit_invite_targets", ("guildId", true));

        Assert.True(isError);
        Assert.Contains("'inviteCode' is required", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_number_written_as_a_string_is_still_accepted()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, $"/guilds/{GuildId}/roles", FakeDiscordHandler.RoleJson(5, "Blue", position: 1));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "save_role", ("name", "Blue"), ("color", "5793266"));

        Assert.False(isError, text);
    }

    [Fact]
    public async Task A_read_failure_inside_a_tool_stays_hidden()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{GuildId}/roles", "not json");
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var (isError, text) = await CallAsync(server, "list_roles", ("guildId", GuildId.ToString()));

        Assert.True(isError);
        Assert.Equal("An error occurred invoking 'list_roles'.", text);
        Assert.NotEmpty(server.Discord.Requests);
    }

    [Fact]
    public async Task The_refusal_is_logged_as_an_expected_error()
    {
        var logs = new CapturedLogs();
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), GuildId.ToString(), logs: logs);

        await CallAsync(server, "save_role", ("color", "red"));

        var line = Assert.Single(logs.Lines, l => l.Category == "Chordly.Tools");
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, line.Level);
        Assert.Contains("The argument 'color' must be an integer", line.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("save_channel", """{"channelId":"1","availableTags":[null]}""", "availableTags[0] is null. Put a tag there or remove the entry")]
    [InlineData("save_channel", """{"name":"ideas","type":"forum","availableTags":[{"name":"a"},null]}""", "availableTags[1] is null")]
    [InlineData("send_message", """{"channelId":"1","embed":{"fields":[null]}}""", "embed.fields[0] is null. Put a field with name and value there or remove the entry")]
    [InlineData("edit_server", """{"welcomeScreen":{"channels":[null]}}""", "welcomeScreen.channels[0] is null. Put a channel with channelId and description there or remove the entry")]
    [InlineData("reorder_roles", """{"moves":[null]}""", "moves[0] is empty")]
    [InlineData("reorder_channels", """{"moves":[null]}""", "moves[0] is empty")]
    [InlineData("delete_message", """{"channelId":"1","messageIds":[null,null]}""", "messageIds[0] is required")]
    public async Task A_null_entry_in_a_list_is_refused_by_name(string tool, string json, string expected)
    {
        using var arguments = JsonDocument.Parse(json);

        var (isError, text, requests) = await Call(tool, [.. arguments.RootElement.EnumerateObject().Select(p => (p.Name, (object?)p.Value))]);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Equal(0, requests);
    }

    private static string Sample(Dictionary<string, int> counts, [Description("Anything")] JsonElement? extra = null) => $"{counts.Count} {extra}";

    [Fact]
    public void A_name_the_client_made_up_is_not_repeated()
    {
        var tool = McpServerTool.Create(Sample);
        using var sent = JsonDocument.Parse("""{"private words":"seven"}""");

        var message = ArgumentBinding.Explain(tool, new Dictionary<string, JsonElement> { ["counts"] = sent.RootElement });

        Assert.Equal("The argument 'counts' does not match the input schema, so the tool was not run. Correct it and call the tool again.", message);
    }

    [Fact]
    public void Nothing_is_said_when_every_argument_can_be_read()
    {
        var tool = McpServerTool.Create(Sample);
        using var sent = JsonDocument.Parse("""{"a":1}""");

        Assert.Null(ArgumentBinding.Explain(tool, new Dictionary<string, JsonElement> { ["counts"] = sent.RootElement, ["unknown"] = sent.RootElement }));
    }
}
