using System.Text.Json.Nodes;
using Chordly.Identity;
using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>Reading, judging and putting back the bot's slash commands.</summary>
public class LiveCommandsTests
{
    private const string Kept = """
        [{"id":"900000000000000001","application_id":"111111111111111111","version":"900000000000000002","default_member_permissions":"32","type":1,
        "name":"play","name_localizations":{"de":"spielen"},"description":"Play","description_localizations":null,"dm_permission":true,"contexts":[0,1],
        "integration_types":[0],"options":[{"type":3,"name":"song","description":"Which","required":true}],"nsfw":false}]
        """;

    private static async Task<JsonArray> RegisteredAsync()
    {
        // What the server itself sends for the command. Discord answers with the same fields and some of its own.
        var discord = new FakeDiscordHandler().On(HttpMethod.Put, $"/applications/{FakeDiscordHandler.BotId}/commands", "[]");
        using var rest = discord.CreateClient();
        await rest.BulkOverwriteGlobalApplicationCommandsAsync(FakeDiscordHandler.BotId, [BotNameCommand.Definition()], cancellationToken: TestContext.Current.CancellationToken);
        return JsonNode.Parse(Assert.Single(discord.Requests).Body!)!.AsArray();
    }

    [Fact]
    public async Task The_command_the_server_registers_is_what_the_run_looks_for()
        => Assert.Null(LiveCommands.BotNameProblem(await RegisteredAsync()));

    [Theory]
    [InlineData("default_member_permissions", "\"0\"")]
    [InlineData("contexts", "[0,1]")]
    [InlineData("integration_types", "[1]")]
    [InlineData("name", "\"other\"")]
    [InlineData("options", "[]")]
    public async Task A_command_that_Discord_keeps_another_way_is_a_problem(string field, string value)
    {
        var commands = await RegisteredAsync();
        commands[0]![field] = JsonNode.Parse(value);

        Assert.NotNull(LiveCommands.BotNameProblem(commands));
    }

    [Fact]
    public async Task A_longest_name_that_is_not_the_registered_one_is_a_problem()
    {
        var commands = await RegisteredAsync();
        commands[0]!["options"]![0]!["options"]![0]!["max_length"] = 5;

        Assert.Contains("set", LiveCommands.BotNameProblem(commands), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_was_there_is_sent_back_without_what_is_Discords_own()
    {
        var path = $"/applications/{FakeDiscordHandler.BotId}/commands";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, path, Kept).On(HttpMethod.Put, path, "[]");
        using var rest = discord.CreateClient();
        var commands = new LiveCommands(rest, FakeDiscordHandler.BotId);

        await commands.WriteAsync(await commands.ReadAsync());

        Assert.Equal(path + "?with_localizations=true", discord.Requests[0].PathAndQuery);
        var sent = Assert.Single(JsonNode.Parse(discord.Requests[1].Body!)!.AsArray())!.AsObject();
        Assert.Equal(["id", "type", "name", "name_localizations", "description", "options", "default_member_permissions", "contexts", "integration_types", "nsfw"], sent.Select(field => field.Key));
        Assert.Equal("spielen", (string?)sent["name_localizations"]!["de"]);
    }

    [Fact]
    public async Task An_empty_list_removes_every_command()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Put, $"/applications/{FakeDiscordHandler.BotId}/commands", "[]");
        using var rest = discord.CreateClient();

        await new LiveCommands(rest, FakeDiscordHandler.BotId).WriteAsync([]);

        Assert.Equal("[]", Assert.Single(discord.Requests).Body);
    }
}
