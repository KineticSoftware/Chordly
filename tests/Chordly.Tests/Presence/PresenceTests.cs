using Chordly.Hosting.Settings;
using Chordly.Hosting;
using Chordly.Identity;
using Chordly.Presence;
using Chordly.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCord.Gateway;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Presence;

public class PresenceTests
{
    [Fact]
    public void Presence_is_on_by_default_with_a_status_that_follows_what_the_bot_does()
    {
        var presence = new ChordlyOptions().Presence;

        Assert.True(presence.Enabled);
        Assert.False(PresenceService.HasFixedText(presence));
        Assert.True(PresenceService.TryBuild(presence, out var built, out _));
        Assert.Contains(Assert.Single(built.Activities!).State, PresenceMood.Pool(ActivityKind.Idle));
    }

    [Theory]
    [InlineData("online", UserStatusType.Online)]
    [InlineData("Idle", UserStatusType.Idle)]
    [InlineData(" dnd ", UserStatusType.DoNotDisturb)]
    [InlineData("", UserStatusType.Online)]
    public void The_status_word_is_read_without_regard_to_case_or_spaces(string status, UserStatusType expected)
    {
        Assert.True(PresenceService.TryBuild(new PresenceOptions { Enabled = true, Status = status }, out var presence, out _));
        Assert.Equal(expected, presence.StatusType);
        Assert.Equal(expected, PresenceService.StatusOf(new PresenceOptions { Status = status }));
    }

    [Fact]
    public void An_activity_becomes_a_custom_status()
    {
        Assert.True(PresenceService.TryBuild(new PresenceOptions { Enabled = true, Activity = "  Helping out  " }, out var presence, out _));

        var activity = Assert.Single(presence.Activities!);
        Assert.Equal(UserActivityType.Custom, activity.Type);
        Assert.Equal("Helping out", activity.State);
        Assert.True(PresenceService.HasFixedText(new PresenceOptions { Activity = "Helping out" }));
    }

    [Theory]
    [InlineData("invisible", "must be online, idle or dnd")]
    [InlineData("busy", "must be online, idle or dnd")]
    public void An_unknown_status_is_refused_at_startup(string status, string expected)
    {
        var options = new ChordlyOptions { Token = "token", Presence = new PresenceOptions { Enabled = true, Status = status } };

        var result = new ChordlyOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(expected, result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_too_long_activity_is_refused_at_startup()
    {
        var options = new ChordlyOptions { Token = "token", Presence = new PresenceOptions { Enabled = true, Activity = new string('x', 129) } };

        Assert.Contains("at most 128", new ChordlyOptionsValidator().Validate(null, options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_disabled_presence_is_not_validated()
    {
        var options = new ChordlyOptions { Token = "token", Presence = new PresenceOptions { Enabled = false, Status = "nonsense" } };

        Assert.True(new ChordlyOptionsValidator().Validate(null, options).Succeeded);
    }

    [Fact]
    public void The_environment_variables_map_onto_the_settings()
    {
        var env = new Dictionary<string, string> { ["CHORDLY_PRESENCE_ENABLED"] = "true", ["CHORDLY_PRESENCE_STATUS"] = "idle", ["CHORDLY_PRESENCE_ACTIVITY"] = "Watching" };
        var configuration = new ConfigurationBuilder().AddDiscordEnvironmentAliases(name => env.GetValueOrDefault(name)).Build();

        var presence = configuration.GetSection("Discord:Presence").Get<PresenceOptions>()!;

        Assert.True(presence.Enabled);
        Assert.Equal("idle", presence.Status);
        Assert.Equal("Watching", presence.Activity);
    }

    [Theory]
    [InlineData(true, null, false, true, false, 2)]
    [InlineData(true, "Fixed text", false, true, false, 1)]
    [InlineData(false, null, false, false, false, 0)]
    [InlineData(true, null, true, false, true, 2)]
    [InlineData(true, "Fixed text", true, false, true, 1)]
    [InlineData(false, null, true, false, true, 1)]
    public void Only_one_gateway_service_runs_and_only_when_something_needs_it(bool presence, string? fixedText, bool commandsOn, bool presenceServiceExpected, bool commandServiceExpected, int hostedServices)
    {
        var values = new Dictionary<string, string?>
        {
            ["Discord:Commands:Enabled"] = commandsOn.ToString(),
            ["Discord:Presence:Enabled"] = presence.ToString(),
            ["Discord:Presence:Activity"] = fixedText,
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddSingleton<IOptions<ChordlyOptions>>(Options.Create(new ChordlyOptions()));

        services.AddBotNameCommand(configuration, TransportKind.Http, TextWriter.Null);

        Assert.Equal(presenceServiceExpected, services.Any(s => s.ServiceType == typeof(PresenceService)));
        Assert.Equal(commandServiceExpected, services.Any(s => s.ServiceType == typeof(BotNameService)));
        // The service that owns the gateway connection, plus the updater that changes the status when no fixed text was given.
        Assert.Equal(hostedServices, services.Count(s => s.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)));
    }

    [Theory]
    [InlineData(true, null, false, true, new[] { "PresenceUpdater", "PresenceService" }, false)]
    [InlineData(true, "Fixed text", false, true, new[] { "PresenceService" }, false)]
    [InlineData(true, null, true, false, new[] { "PresenceUpdater", "BotNameService" }, true)]
    [InlineData(false, null, true, true, new[] { "BotNameService" }, false)]
    public void The_gateway_services_can_be_built_from_the_registrations_and_stdio_gets_a_warning(bool presence, string? fixedText, bool commandsOn, bool http, string[] expected, bool warns)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Discord:Commands:Enabled"] = commandsOn.ToString(),
            ["Discord:Presence:Enabled"] = presence.ToString(),
            ["Discord:Presence:Activity"] = fixedText,
        }).Build();
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Services.AddSingleton<IOptions<ChordlyOptions>>(Options.Create(new ChordlyOptions { Token = Support.FakeDiscordHandler.Token }));
        builder.Services.AddSingleton(new Support.FakeDiscordHandler().CreateClient());
        builder.Services.AddDiscordToolServices();
        using StringWriter log = new();

        builder.Services.AddBotNameCommand(configuration, http ? TransportKind.Http : TransportKind.Stdio, log);
        using var host = builder.Build();

        var built = host.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().Select(s => s.GetType().Name).Where(n => n is "PresenceUpdater" or "PresenceService" or "BotNameService");
        Assert.Equal(expected.Order(), built.Order());
        Assert.Equal(warns, log.ToString().Contains("/botname is enabled on the stdio transport", StringComparison.Ordinal));
    }

    // ---- the status follows what the bot does ----

    [Fact]
    public void Every_phrase_fits_in_a_status_and_none_names_a_tool()
    {
        foreach (var kind in Enum.GetValues<ActivityKind>())
        {
            Assert.NotEmpty(PresenceMood.Pool(kind));
            Assert.All(PresenceMood.Pool(kind), phrase =>
            {
                Assert.InRange(phrase.Length, 1, 128);
                Assert.DoesNotContain('_', phrase);
            });
            Assert.Contains(PresenceMood.Pick(kind), PresenceMood.Pool(kind));
        }
    }

    [Fact]
    public void Every_kind_has_twelve_phrases()
        => Assert.All(Enum.GetValues<ActivityKind>(), kind => Assert.Equal(12, PresenceMood.Pool(kind).Length));

    [Fact]
    public void Each_kind_has_its_own_phrases()
    {
        var all = Enum.GetValues<ActivityKind>().SelectMany(PresenceMood.Pool).ToArray();

        Assert.Equal(all.Length, all.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void The_most_serious_kind_in_flight_wins_and_the_status_lingers_before_going_idle()
    {
        var activity = new PresenceActivity();
        Assert.Equal(ActivityKind.Idle, activity.Current(System.Diagnostics.Stopwatch.GetTimestamp()));

        activity.Begin(ActivityKind.Read);
        Assert.Equal(ActivityKind.Read, activity.Current(System.Diagnostics.Stopwatch.GetTimestamp()));
        activity.Begin(ActivityKind.Write);
        Assert.Equal(ActivityKind.Write, activity.Current(System.Diagnostics.Stopwatch.GetTimestamp()));
        activity.Begin(ActivityKind.Destructive);
        Assert.Equal(ActivityKind.Destructive, activity.Current(System.Diagnostics.Stopwatch.GetTimestamp()));

        activity.End(ActivityKind.Destructive);
        activity.End(ActivityKind.Write);
        Assert.Equal(ActivityKind.Read, activity.Current(System.Diagnostics.Stopwatch.GetTimestamp()));

        activity.End(ActivityKind.Read);
        var just = System.Diagnostics.Stopwatch.GetTimestamp();
        Assert.Equal(ActivityKind.Read, activity.Current(just));
        var later = just + (long)(System.Diagnostics.Stopwatch.Frequency * (PresenceActivity.Linger.TotalSeconds + 1));
        Assert.Equal(ActivityKind.Idle, activity.Current(later));
    }

    [Fact]
    public void An_unbalanced_end_never_leaves_a_negative_count()
    {
        var activity = new PresenceActivity();

        activity.End(ActivityKind.Write);
        activity.Begin(ActivityKind.Read);

        Assert.Equal(ActivityKind.Read, activity.Current(System.Diagnostics.Stopwatch.GetTimestamp()));
    }

    [Fact]
    public async Task Tool_calls_tell_the_activity_tracker_what_they_are()
    {
        var channel = FakeDiscordHandler.ChannelJson(ChannelId, 0, GuildId, "general");
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", channel);
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());

        var before = server.Services.GetRequiredService<PresenceActivity>();
        Assert.Equal(ActivityKind.Idle, before.Current(System.Diagnostics.Stopwatch.GetTimestamp()));
        await McpTestHelpers.CallAsync(server, "get_channel", ("channelId", ChannelId.ToString()));

        // The call has ended, so the status still shows what it just did (reading).
        Assert.Equal(ActivityKind.Read, before.Current(System.Diagnostics.Stopwatch.GetTimestamp()));
    }

    [Fact]
    public void An_unset_presence_with_a_bad_status_is_still_refused_at_startup()
    {
        var options = new ChordlyOptions { Token = "token", Presence = new PresenceOptions { Status = "busy" } };

        Assert.True(new ChordlyOptionsValidator().Validate(null, options).Failed);
    }
}
