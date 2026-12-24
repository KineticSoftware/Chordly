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

    [Theory]
    [InlineData(null, "The argument 'roleId' is required but was not sent")]
    [InlineData(5, "The argument 'roleId' must be a string, but a number was sent")]
    public async Task A_call_with_a_bad_argument_is_refused_without_asking(int? roleId, string expected)
    {
        var asked = new List<string>();
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => o.ConfirmDestructive = true, clientOptions: Client(Accept, asked));

        var (isError, text) = await CallAsync(server, "delete_role", roleId is null ? [] : [("roleId", roleId)]);

        Assert.True(isError);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Empty(asked);
        Assert.Empty(server.Discord.Requests);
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
    public async Task A_client_that_cannot_answer_is_refused()
    {
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => o.ConfirmDestructive = true);

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("cannot be asked to confirm delete_role", text, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", text, StringComparison.Ordinal);
        Assert.Empty(server.Discord.Requests);
    }

    [Fact]
    public async Task A_client_that_only_opens_links_cannot_be_asked()
    {
        var asked = new List<string>();
        var client = Client(Accept, asked);
        client.Capabilities!.Elicitation = new ElicitationCapability { Url = new UrlElicitationCapability() };
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => o.ConfirmDestructive = true, clientOptions: client);

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("cannot be asked", text, StringComparison.Ordinal);
        Assert.Empty(asked);
    }

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    [InlineData("2026-07-28")]
    public async Task A_client_on_stdio_is_asked_whatever_protocol_version_it_speaks(string version)
    {
        var asked = new List<string>();
        var client = Client(Accept, asked);
        client.ProtocolVersion = version;
        await using var server = await TestMcpServer.StartAsync(Discord(), GuildId.ToString(), configure: o => o.ConfirmDestructive = true, clientOptions: client);

        var (isError, text) = await CallAsync(server, "delete_role", ("roleId", RoleId.ToString()));

        Assert.False(isError, text);
        Assert.Single(asked);
    }

    [Fact]
    public async Task Over_http_a_current_client_is_asked_and_nothing_is_deleted_when_it_declines()
    {
        var asked = new List<string>();
        var discord = Discord();
        var logs = new CapturedLogs();
        await using var server = await TestHttpMcpServer.StartAsync(discord, o => o.ConfirmDestructive = true, Client(Decline, asked), logs);

        var (isError, text) = await server.CallAsync("delete_role", ("roleId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("did not confirm delete_role (decline)", text, StringComparison.Ordinal);
        Assert.Single(asked);
        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Delete);
        Assert.Contains(logs.Lines, e => e.Message.Contains("asked the client for input", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Lines, e => e.Message.Contains("FAILED", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Over_http_an_accepted_confirmation_runs_the_tool_once()
    {
        var asked = new List<string>();
        var discord = Discord();
        await using var server = await TestHttpMcpServer.StartAsync(discord, o => o.ConfirmDestructive = true, Client(Accept, asked));

        var (isError, text) = await server.CallAsync("delete_role", ("roleId", RoleId.ToString()));

        Assert.False(isError, text);
        Assert.Single(asked);
        Assert.Single(discord.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    public async Task Over_http_an_older_client_cannot_be_asked_so_nothing_is_deleted(string version)
    {
        var asked = new List<string>();
        var discord = Discord();
        var client = Client(Accept, asked);
        client.ProtocolVersion = version;
        await using var server = await TestHttpMcpServer.StartAsync(discord, o => o.ConfirmDestructive = true, client);

        var (isError, text) = await server.CallAsync("delete_role", ("roleId", RoleId.ToString()));

        Assert.True(isError);
        Assert.Contains("cannot be asked to confirm delete_role", text, StringComparison.Ordinal);
        Assert.Empty(asked);
        Assert.Empty(discord.Requests);
    }

    [Fact]
    public async Task Over_http_an_older_client_is_not_held_back_when_the_option_is_off()
    {
        var discord = Discord();
        var client = Client(Decline, []);
        client.ProtocolVersion = "2025-06-18";
        await using var server = await TestHttpMcpServer.StartAsync(discord, clientOptions: client);

        var (isError, text) = await server.CallAsync("delete_role", ("roleId", RoleId.ToString()));

        Assert.False(isError, text);
        Assert.Single(discord.Requests, r => r.Method == HttpMethod.Delete);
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
