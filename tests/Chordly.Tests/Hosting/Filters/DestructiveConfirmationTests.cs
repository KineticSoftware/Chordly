using Chordly.Hosting.Settings;
using Chordly.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Hosting.Filters;

/// <summary>The optional confirmation before a destructive tool runs (R-019).</summary>
public class DestructiveConfirmationTests
{
    private const ulong RoleId = 600000000000000002;

    private static FakeDiscordHandler Discord()
        => new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", $"[{FakeDiscordHandler.RoleJson(GuildId, "@everyone", position: 0)},{FakeDiscordHandler.RoleJson(RoleId, "Guests", position: 1)}]")
            .On(HttpMethod.Delete, $"/guilds/{GuildId}/roles/{RoleId}", string.Empty, System.Net.HttpStatusCode.NoContent);

    private static McpClientOptions Client(Func<ElicitRequestParams?, ElicitResult> answer, List<string> asked)
        => new()
        {
            Capabilities = new ClientCapabilities { Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() } },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, _) =>
                {
                    asked.Add(request?.Message ?? string.Empty);
                    return ValueTask.FromResult(answer(request));
                },
            },
        };

    private static ElicitResult Accept(ElicitRequestParams? _) => new() { Action = "accept" };

    private static ElicitResult Decline(ElicitRequestParams? _) => new() { Action = "decline" };

    [Fact]
    public async Task Nothing_is_asked_unless_the_option_is_on()
    {
        var asked = new List<string>();
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), clientOptions: Client(Decline, asked));

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()));

        Assert.False(isError, text);
        Assert.Empty(asked);
        Assert.Contains(server.Discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Nothing_is_asked_in_preview_mode_and_the_change_is_previewed()
    {
        var asked = new List<string>();
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => (o.ConfirmDestructive, o.Preview) = (true, true), clientOptions: Client(Decline, asked));

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Empty(asked);
        Assert.Contains("DELETE guilds/", text, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task An_accepted_confirmation_runs_the_tool_and_the_question_names_the_tool_and_its_arguments()
    {
        var asked = new List<string>();
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => o.ConfirmDestructive = true, clientOptions: Client(Accept, asked));

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()), ("reason", "tidy up"));

        Assert.False(isError, text);
        var question = Assert.Single(asked);
        Assert.Contains("Run delete_role with", question, StringComparison.Ordinal);
        Assert.Contains($"roleId=\"{RoleId}\"", question, StringComparison.Ordinal);
        Assert.Contains(server.Discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task A_declined_confirmation_stops_the_tool_before_it_calls_discord()
    {
        var asked = new List<string>();
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => o.ConfirmDestructive = true, clientOptions: Client(Decline, asked));

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("did not confirm delete_role (decline)", text, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", text, StringComparison.Ordinal);
        Assert.Empty(server.Discord.Requests);
    }

    [Fact]
    public async Task A_client_that_cannot_answer_is_not_asked_and_the_tool_runs()
    {
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => o.ConfirmDestructive = true);

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()));

        Assert.False(isError, text);
        Assert.Contains(server.Discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Tools_that_do_not_destroy_anything_are_never_asked_about()
    {
        var asked = new List<string>();
        var discord = Discord().On(HttpMethod.Patch, $"/guilds/{GuildId}/roles/{RoleId}", FakeDiscordHandler.RoleJson(RoleId, "Renamed", position: 1));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString(), configure: o => o.ConfirmDestructive = true, clientOptions: Client(Decline, asked));

        var read = await CallAsync(server, "list_roles");
        var write = await CallAsync(server, "save_role", ("roleId", RoleId.ToString()), ("name", "Renamed"));

        Assert.False(read.IsError, read.Text);
        Assert.False(write.IsError, write.Text);
        Assert.Empty(asked);
    }

    [Fact]
    public void The_environment_variable_turns_the_option_on()
    {
        var values = new Dictionary<string, string?> { ["CHORDLY_DISCORD_TOKEN"] = "x", ["CHORDLY_CONFIRM_DESTRUCTIVE"] = "true" };
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddDiscordEnvironmentAliases(name => values.GetValueOrDefault(name)).Build();

        Assert.Equal("true", configuration["Discord:ConfirmDestructive"]);
    }
}
