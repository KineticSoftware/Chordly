using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Identity;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Chordly.Tests.Identity;

/// <summary>The changes the server makes on its own at start-up are held back by preview mode too (R-117).</summary>
public sealed class PreviewStartupTests : IDisposable
{
    private const ulong Guild = 444444444444444444;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "chordly-preview-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static FakeDiscordHandler Discord()
        => new FakeDiscordHandler()
            .On(HttpMethod.Get, "/users/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","username":"bot","discriminator":"0","avatar":null,"bot":true}""")
            .On(HttpMethod.Get, "/applications/@me", $$"""{"id":"{{FakeDiscordHandler.BotId}}","name":"app","description":"","flags":0,"bot_public":false,"bot_require_code_grant":false,"verify_key":"00","team":null}""")
            .On(HttpMethod.Get, $"/guilds/{Guild}/members/{FakeDiscordHandler.BotId}", FakeDiscordHandler.MemberJson(FakeDiscordHandler.BotId, "bot", nick: "Other"));

    private static void NothingChanged(FakeDiscordHandler discord) => Assert.All(discord.Requests, r => Assert.True(r.Method == HttpMethod.Get, $"{r.Method} {r.PathAndQuery} was sent"));

    [Fact]
    public async Task The_configured_identity_is_not_applied_and_the_log_says_why()
    {
        var discord = Discord();
        using StringWriter log = new();

        await new IdentityApplier(discord.CreateClient(preview: true), new IdentityStore(_directory), log)
            .ApplyAsync(new(Guild), new BotIdentityOptions { ApplyOnStartup = true, Nickname = "Aurora" }, TestContext.Current.CancellationToken);

        Assert.Contains("WARNING: the bot identity was not applied: Preview mode", log.ToString(), StringComparison.Ordinal);
        NothingChanged(discord);
    }

    [Fact]
    public async Task A_drifted_name_is_not_put_back_and_the_log_says_why()
    {
        var discord = Discord();
        IdentityStore store = new(_directory);
        store.Update(new(Guild), _ => new StoredIdentity("Aurora", null));
        List<string> log = [];

        var applied = await new IdentityService(discord.CreateClient(preview: true), store, Policies.Open)
            .EnforceAsync(m => { log.Add(m); return Task.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.Equal(0, applied);
        Assert.Contains("was not restored: Preview mode", Assert.Single(log), StringComparison.Ordinal);
        NothingChanged(discord);
    }

    [Fact]
    public async Task The_command_is_not_registered_but_is_still_listened_for()
    {
        var discord = Discord();
        await using var server = await TestMcpServer.StartAsync(discord, configure: o => o.Preview = true);
        var rest = server.Services.GetRequiredService<NetCord.Rest.RestClient>();
        IdentityStore store = new(_directory);
        using FakeGateway gateway = new(discord);
        using StringWriter log = new();
        await using var service = new BotNameService(
            Options.Create(new ChordlyOptions { Token = FakeDiscordHandler.Token, Preview = true }),
            rest,
            server.Services.GetRequiredService<BotNameCommand>(),
            new IdentityService(rest, store, Policies.Open),
            store,
            log,
            gateway);

        await service.StartAsync(TestContext.Current.CancellationToken);

        Assert.Contains("the /botname command was not registered, because preview mode", log.ToString(), StringComparison.Ordinal);
        Assert.Contains("Listening for the /botname command", log.ToString(), StringComparison.Ordinal);
        Assert.NotNull(gateway.Client);
        NothingChanged(discord);
    }

    [Fact]
    public void The_environment_variable_turns_preview_mode_on()
    {
        var values = new Dictionary<string, string?> { ["CHORDLY_PREVIEW"] = "true" };

        var configuration = new ConfigurationBuilder().AddDiscordEnvironmentAliases(name => values.GetValueOrDefault(name)).Build();

        Assert.True(configuration.GetSection(ChordlyOptions.SectionName).Get<ChordlyOptions>()!.Preview);
    }
}
