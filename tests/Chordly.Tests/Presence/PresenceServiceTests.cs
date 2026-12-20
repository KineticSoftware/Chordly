using Chordly.Hosting.Settings;
using Chordly.Presence;
using Chordly.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord;

namespace Chordly.Tests.Presence;

/// <summary>The service that keeps the bot shown as online, and the updater that changes its status, run against a fake gateway and a clock the test moves.</summary>
public class PresenceServiceTests
{
    private static PresenceService ServiceFor(FakeGateway gateway, PresenceLink link, TextWriter log, PresenceOptions? settings = null)
    {
        PresenceService.TryBuild(settings ?? new PresenceOptions(), out var presence, out _);
        return new PresenceService(Options.Create(new ChordlyOptions { Token = FakeDiscordHandler.Token }), presence!, link, log, gateway);
    }

    [Fact]
    public async Task The_service_connects_with_the_presence_and_disconnects_when_stopped()
    {
        FakeGateway gateway = new(new FakeDiscordHandler());
        PresenceLink link = new();
        using StringWriter log = new();
        await using var service = ServiceFor(gateway, link, log, new PresenceOptions { Activity = "Helping out" });

        await service.StartAsync(TestContext.Current.CancellationToken);

        Assert.Same(gateway.Client, link.Client);
        Assert.Contains("The bot is shown as online", log.ToString(), StringComparison.Ordinal);
        var identify = await gateway.WaitForSentAsync(m => m.Contains("\"op\":2", StringComparison.Ordinal));
        Assert.Contains("Helping out", identify, StringComparison.Ordinal);

        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(link.Client);
        Assert.True(gateway.Closed);
    }

    [Fact]
    public async Task The_service_says_so_and_carries_on_when_it_cannot_connect()
    {
        FakeGateway gateway = new(new FakeDiscordHandler()) { OpenFailure = new HttpRequestException("no route to host") };
        PresenceLink link = new();
        using StringWriter log = new();
        await using var service = ServiceFor(gateway, link, log);

        await service.StartAsync(TestContext.Current.CancellationToken);

        Assert.Contains("WARNING: the bot could not be shown as online: no route to host", log.ToString(), StringComparison.Ordinal);
        Assert.Null(link.Client);
    }

    [Fact]
    public async Task The_service_can_be_stopped_before_it_was_started()
    {
        PresenceLink link = new();
        await using var service = ServiceFor(new FakeGateway(new FakeDiscordHandler()), link, TextWriter.Null);

        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(link.Client);
    }

    /// <summary>Runs an updater whose clock the test moves, a second at a time, until <paramref name="done"/> is true or a virtual minute has passed.</summary>
    private static async Task<IReadOnlyList<(LogLevel Level, string Message)>> RunUpdaterAsync(GatewayClient? client, Func<IReadOnlyList<(LogLevel Level, string Message)>, bool> done, Action<PresenceActivity>? configure = null)
    {
        CapturedLogs logs = new();
        using var factory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
        ManualTimeProvider time = new();
        PresenceActivity activity = new();
        configure?.Invoke(activity);
        using PresenceUpdater updater = new(activity, new PresenceLink { Client = client }, UserStatusType.Online, TimeSpan.FromSeconds(30), factory.CreateLogger<PresenceUpdater>(), time);

        await updater.StartAsync(TestContext.Current.CancellationToken);
        for (var second = 0; second < 60; second++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(10, TestContext.Current.CancellationToken);
            if (done([.. logs.Lines.Select(l => (l.Level, l.Message))]))
            {
                break;
            }
        }

        await updater.StopAsync(TestContext.Current.CancellationToken);
        return [.. logs.Lines.Select(l => (l.Level, l.Message))];
    }

    [Fact]
    public async Task The_updater_waits_quietly_while_there_is_no_connection()
    {
        var lines = await RunUpdaterAsync(null, _ => false, a => a.Begin(ActivityKind.Write));

        Assert.Empty(lines);
    }

    [Fact]
    public async Task The_updater_tries_again_later_when_the_connection_is_not_ready()
    {
        using GatewayClient client = new(new BotToken(FakeDiscordHandler.Token));

        var lines = await RunUpdaterAsync(client, l => l.Any(x => x.Message.StartsWith("Could not change the status yet", StringComparison.Ordinal)), a => a.Begin(ActivityKind.Write));

        Assert.Contains(lines, l => l.Level == LogLevel.Debug && l.Message.StartsWith("Could not change the status yet", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_updater_changes_the_status_once_the_minimum_gap_has_passed()
    {
        FakeGateway gateway = new(new FakeDiscordHandler());
        var client = gateway.Create(FakeDiscordHandler.Token, null);
        await client.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
        gateway.PushHello();
        await gateway.WaitForSentAsync(m => m.Contains("\"op\":2", StringComparison.Ordinal));
        gateway.PushReady();

        var lines = await RunUpdaterAsync(client, l => l.Any(x => x.Message.StartsWith("Status is now", StringComparison.Ordinal)), a => a.Begin(ActivityKind.Write));

        Assert.Contains(lines, l => l.Level == LogLevel.Debug && l.Message.StartsWith("Status is now Write:", StringComparison.Ordinal));
        Assert.Contains("\"op\":3", await gateway.WaitForSentAsync(m => m.Contains("\"op\":3", StringComparison.Ordinal)), StringComparison.Ordinal);
        await client.CloseAsync(cancellationToken: TestContext.Current.CancellationToken);
        client.Dispose();
    }
}
