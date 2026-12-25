using System.Net;
using Chordly.Configuration;
using Chordly.Identity;
using Chordly.Presence;
using Chordly.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Identity;

/// <summary>The service behind /botname: registering the command, listening on the gateway and answering each use, run against a fake gateway.</summary>
public class BotNameServiceTests
{
    private const string Token = "interaction-token";
    private const ulong InteractionId = 800000000000000001;

    private static string ApplicationJson
        => $$"""{"id":"{{FakeDiscordHandler.BotId}}","name":"app","description":"","flags":0,"bot_public":false,"bot_require_code_grant":false,"verify_key":"00","team":null}""";

    private static FakeDiscordHandler Discord()
        => new FakeDiscordHandler()
            .On(HttpMethod.Get, "/applications/@me", ApplicationJson)
            .On(HttpMethod.Get, "/users/@me/guilds", "[]")
            .On(HttpMethod.Put, $"/applications/{FakeDiscordHandler.BotId}/commands", "[]")
            .On(HttpMethod.Post, $"/interactions/{InteractionId}/{Token}/callback", "{}")
            .On(HttpMethod.Patch, $"/webhooks/{FakeDiscordHandler.BotId}/{Token}/messages/@original", FakeDiscordHandler.MessageJson(1, FakeDiscordHandler.BotId, "ok"));

    private static BotNameService ServiceFor(TestMcpServer server, FakeGateway gateway, IdentityStore store, TextWriter log, PresenceLink? link = null, Action<ChordlyOptions>? configure = null)
    {
        ChordlyOptions options = new() { Token = FakeDiscordHandler.Token };
        configure?.Invoke(options);
        return new BotNameService(
            Options.Create(options),
            server.Services.GetRequiredService<NetCord.Rest.RestClient>(),
            server.Services.GetRequiredService<BotNameCommand>(),
            new IdentityService(server.Services.GetRequiredService<NetCord.Rest.RestClient>(), store, Policies.Open),
            store,
            log,
            gateway,
            link: link);
    }

    private static Task<string> WaitForReplyAsync(FakeDiscordHandler discord, FakeGateway gateway)
        => WaitAsync(gateway, () => discord.Requests.FirstOrDefault(r => r.Method == HttpMethod.Patch && r.PathAndQuery.EndsWith("/messages/@original", StringComparison.Ordinal))?.Body);

    private static async Task<string> WaitAsync(FakeGateway gateway, Func<string?> read)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (started.Elapsed < TimeSpan.FromSeconds(30))
        {
            if (read() is { } found)
            {
                return found;
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("Discord did not receive the request the test waited for. The client logged:" + Environment.NewLine + gateway.ClientLog);
    }

    [Fact]
    public async Task The_service_registers_the_command_listens_on_the_gateway_and_stops_cleanly()
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord);
        FakeGateway gateway = new(discord);
        PresenceLink link = new();
        using StringWriter log = new();
        await using var service = ServiceFor(server, gateway, server.Services.GetRequiredService<IdentityStore>(), log, link);

        await service.StartAsync(TestContext.Current.CancellationToken);

        var registered = Assert.Single(discord.Requests, r => r.Method == HttpMethod.Put && r.PathAndQuery.EndsWith("/commands", StringComparison.Ordinal));
        Assert.Contains("botname", registered.Body, StringComparison.Ordinal);
        Assert.Contains("The /botname command is registered and listening", log.ToString(), StringComparison.Ordinal);
        Assert.Same(gateway.Client, link.Client);

        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(link.Client);
        Assert.True(gateway.Closed);
    }

    [Fact]
    public async Task The_service_puts_stored_identities_back_at_start_up_when_asked()
    {
        var directory = Path.Combine(Path.GetTempPath(), "chordly-enforce-" + Guid.NewGuid().ToString("N"));
        try
        {
            IdentityStore store = new(directory);
            store.Update(new(GuildId), _ => new StoredIdentity("Aurora", null));
            var discord = Discord()
                .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"carlbot","discriminator":"0","avatar":null,"bot":true}""")
                .On(HttpMethod.Get, $"/guilds/{GuildId}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", null, bot: true))
                .On(HttpMethod.Patch, $"/guilds/{GuildId}/members/@me", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "carlbot", "Aurora", bot: true));
            await using var server = await TestMcpServer.StartAsync(discord);
            using StringWriter log = new();
            await using var service = ServiceFor(server, new FakeGateway(discord), store, log, configure: o => o.Commands.EnforceIdentity = true);

            await service.StartAsync(TestContext.Current.CancellationToken);

            Assert.True(log.ToString().Contains("Restored the stored bot identity in 1 server(s).", StringComparison.Ordinal), log.ToString());
            Assert.Contains("Aurora", Assert.Single(discord.Requests, r => r.Method == HttpMethod.Patch && r.PathAndQuery.EndsWith("/members/@me", StringComparison.Ordinal)).Body, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task The_service_reports_a_discord_failure_and_the_server_carries_on()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/applications/@me", FakeDiscordHandler.Error(0, "down"), HttpStatusCode.InternalServerError);
        await using var server = await TestMcpServer.StartAsync(discord);
        using StringWriter log = new();
        PresenceLink link = new();
        await using var service = ServiceFor(server, new FakeGateway(discord), server.Services.GetRequiredService<IdentityStore>(), log, link);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Contains("WARNING: the /botname command could not be started: Discord API error 500", log.ToString(), StringComparison.Ordinal);
        Assert.Null(link.Client);
    }

    [Fact]
    public async Task The_service_says_when_the_identity_store_was_set_aside()
    {
        var directory = Path.Combine(Path.GetTempPath(), "chordly-aside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, IdentityStore.FileName), "{ not json", TestContext.Current.CancellationToken);
            IdentityStore store = new(directory);
            Assert.Null(store.Get(new(1)));
            Assert.NotNull(store.SetAsidePath);
            var discord = Discord();
            await using var server = await TestMcpServer.StartAsync(discord);
            using StringWriter log = new();
            await using var service = ServiceFor(server, new FakeGateway(discord), store, log);

            await service.StartAsync(TestContext.Current.CancellationToken);

            Assert.Contains("the identity store could not be read and was set aside as", log.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("0", "[{\"name\":\"show\",\"type\":1,\"options\":[]}]", "You need the Manage Server permission")]
    [InlineData("32", "[]", "Choose set, reset, show or bio.")]
    public async Task A_use_of_the_command_is_answered_privately_within_the_deferred_reply(string permissions, string options, string expected)
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord);
        FakeGateway gateway = new(discord);
        using StringWriter log = new();
        await using var service = ServiceFor(server, gateway, server.Services.GetRequiredService<IdentityStore>(), log);
        await service.StartAsync(TestContext.Current.CancellationToken);

        await gateway.ConnectAsync();
        gateway.PushSlashCommand("botname", 444444444444444444, options, permissions, InteractionId, Token);
        var reply = await WaitForReplyAsync(discord, gateway);

        Assert.Contains(expected, reply, StringComparison.Ordinal);
        var deferred = Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post && r.PathAndQuery.EndsWith("/callback", StringComparison.Ordinal));
        Assert.Contains("\"type\":5", deferred.Body, StringComparison.Ordinal);
        Assert.Contains("64", deferred.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_use_outside_a_server_is_told_the_command_only_works_in_one()
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord);
        FakeGateway gateway = new(discord);
        using StringWriter log = new();
        await using var service = ServiceFor(server, gateway, server.Services.GetRequiredService<IdentityStore>(), log);
        await service.StartAsync(TestContext.Current.CancellationToken);

        await gateway.ConnectAsync();
        gateway.PushSlashCommand("botname", null, "[]", interactionId: InteractionId, token: Token);

        Assert.Contains("This command only works inside a server.", await WaitForReplyAsync(discord, gateway), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Other_commands_are_ignored()
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord);
        FakeGateway gateway = new(discord);
        using StringWriter log = new();
        await using var service = ServiceFor(server, gateway, server.Services.GetRequiredService<IdentityStore>(), log);
        await service.StartAsync(TestContext.Current.CancellationToken);

        await gateway.ConnectAsync();
        gateway.PushSlashCommand("other", 444444444444444444, "[]", interactionId: InteractionId, token: Token);
        gateway.PushSlashCommand("botname", null, "[]", interactionId: InteractionId, token: Token);
        await WaitForReplyAsync(discord, gateway);

        Assert.Single(discord.Requests, r => r.Method == HttpMethod.Post && r.PathAndQuery.EndsWith("/callback", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_reply_that_cannot_be_sent_is_logged_and_the_service_keeps_listening()
    {
        var discord = Discord().On(HttpMethod.Post, $"/interactions/{InteractionId}/{Token}/callback", FakeDiscordHandler.Error(0, "down"), HttpStatusCode.InternalServerError);
        await using var server = await TestMcpServer.StartAsync(discord);
        FakeGateway gateway = new(discord);
        using StringWriter log = new();
        await using var service = ServiceFor(server, gateway, server.Services.GetRequiredService<IdentityStore>(), log);
        await service.StartAsync(TestContext.Current.CancellationToken);

        await gateway.ConnectAsync();
        gateway.PushSlashCommand("botname", null, "[]", interactionId: InteractionId, token: Token);
        await WaitAsync(gateway, () => log.ToString().Contains("could not answer /botname", StringComparison.Ordinal) ? "logged" : null);

        Assert.DoesNotContain(discord.Requests, r => r.Method == HttpMethod.Patch);
    }
}
