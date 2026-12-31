using System.Net;
using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>The restore as a whole: the server check, the retries, and what it says.</summary>
public class LiveRestoreTests
{
    /// <summary>Words of the made-up server that must never be said.</summary>
    private static readonly string[] s_secrets =
    [
        LiveRestoreFake.Text(LiveRestoreFake.Guild), LiveRestoreFake.Text(LiveRestoreFake.Bot), LiveRestoreFake.Text(LiveRestoreFake.Member),
        LiveRestoreFake.Text(LiveRestoreFake.Target), LiveRestoreFake.General, LiveRestoreFake.Rules, "Test server", "A place to test", "abcdef",
    ];

    /// <summary>A server that is as it should be is only read.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Nothing_is_sent_when_all_is_right()
    {
        var fake = new LiveRestoreFake();

        var result = await fake.RunAsync(
            ("NAME", "Test server"), ("DESCRIPTION", "A place to test"), ("VERIFICATION_LEVEL", "low"), ("NOTIFICATIONS", "only_mentions"),
            ("CONTENT_FILTER", "all_members"), ("LOCALE", "en-US"), ("AFK_TIMEOUT", "300"), ("BOOST_BAR", "false"), ("SYSTEM_CHANNEL_FLAGS", "none"),
            ("SYSTEM_CHANNEL", "general"), ("RULES_CHANNEL", "#rules"), ("UPDATES_CHANNEL", "general"), ("AFK_CHANNEL", "lounge"),
            ("SAFETY_ALERTS_CHANNEL", "none"), ("ICON", "none"), ("DISCOVERY_SPLASH", "None"),
            ("WIDGET", "false"), ("WIDGET_CHANNEL", "none"), ("WELCOME_SCREEN", "false"), ("WELCOME_DESCRIPTION", "Welcome"),
            ("WELCOME_CHANNELS", "none"), ("ONBOARDING", "false"), ("ONBOARDING_MODE", "default"), ("ONBOARDING_CHANNELS", "none"),
            ("BOT_NICKNAME", "none"), ("CHORDLY_LIVE_MEMBER_TOKEN", LiveRestoreFake.TokenOf(LiveRestoreFake.Member)),
            ("CHORDLY_LIVE_BAN_USER_ID", LiveRestoreFake.Text(LiveRestoreFake.Target)));

        Assert.Empty(fake.Writes);
        Assert.Empty(result.Changed);
        Assert.Empty(result.Left);
        Assert.Empty(result.Unset);
        Assert.Empty(result.Warnings);
        Assert.Contains("Nothing had to be put back.", result.Report(), StringComparison.Ordinal);
    }

    /// <summary>With no value given, nothing about the server changes, and the report says which values are missing.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Settings_without_a_value_are_left_alone_and_said_so()
    {
        var fake = new LiveRestoreFake();
        fake.Server["verification_level"] = 4;

        var result = await fake.RunAsync();

        Assert.Empty(fake.Writes);
        Assert.Contains("VERIFICATION_LEVEL", result.Unset);
        Assert.Contains("Left alone, as no value is set for CHORDLY_LIVE_SERVER_...: NAME, DESCRIPTION", result.Report(), StringComparison.Ordinal);
    }

    /// <summary>A second run finds nothing left to do.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_restore_can_run_again()
    {
        var fake = new LiveRestoreFake();
        fake.Server["name"] = "Test server chordly-live";
        fake.Lists[$"/guilds/{LiveRestoreFake.Guild}/roles"].Add((JsonNode)new JsonObject { ["id"] = "5", ["name"] = "chordly-live-role" });

        var first = await fake.RunAsync();
        var sent = fake.Writes.Count;
        var second = await fake.RunAsync();

        Assert.Equal(["a role of the live test", "the server's name"], first.Changed);
        Assert.Empty(second.Changed);
        Assert.Equal(sent, fake.Writes.Count);
    }

    /// <summary>A bot that is in another server, or in more than one, changes nothing and says no server's name or ID.</summary>
    /// <param name="alsoInTheTestServer">Whether the other server comes with the test server.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_wrong_server_changes_nothing(bool alsoInTheTestServer)
    {
        var fake = new LiveRestoreFake();
        fake.Server["name"] = "Test server chordly-live";
        if (!alsoInTheTestServer)
        {
            fake.Servers.Clear();
        }

        fake.Servers.Add((JsonNode)new JsonObject { ["id"] = "555555555555555555", ["name"] = "A real server" });

        var refused = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync());

        Assert.Empty(fake.Writes);
        Assert.Single(fake.Handler.Requests);
        Assert.StartsWith("Nothing was changed.", refused.Message, StringComparison.Ordinal);
        Assert.All([.. s_secrets, "555555555555555555", "A real server"], secret => Assert.DoesNotContain(secret, refused.Message, StringComparison.Ordinal));
    }

    /// <summary>One of the two reads everything waits for is made again when it fails.</summary>
    /// <param name="path">The read that fails.</param>
    /// <param name="failures">How many times it fails.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("/users/@me/guilds", 1)]
    [InlineData("/users/@me/guilds", LiveRestore.Rounds - 1)]
    [InlineData("/users/@me", LiveRestore.Rounds - 1)]
    public async Task An_opening_read_is_made_again(string path, int failures)
    {
        var fake = new LiveRestoreFake();
        fake.Server["name"] = "Test server chordly-live";
        var answer = fake.Handler.Override!;
        var failed = 0;
        fake.Handler.Override = request => request.PathAndQuery == path && failed < failures && ++failed > 0
            ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : answer(request);

        var result = await fake.RunAsync();

        Assert.Equal(failures, failed);
        Assert.Empty(result.Left);
        Assert.Equal("Test server", (string?)fake.Server["name"]);
    }

    /// <summary>A read that keeps failing stops the run, with nothing changed.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task An_opening_read_that_keeps_failing_stops_the_run()
    {
        var fake = new LiveRestoreFake();
        fake.Handler.Override = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);

        var stopped = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync());

        Assert.Equal("The restore stopped: HTTP 502", stopped.Message);
        Assert.Equal(LiveRestore.Rounds, fake.Handler.Requests.Count);
    }

    /// <summary>A variable that holds something it cannot stops the run before Discord is asked anything.</summary>
    /// <param name="variable">The variable.</param>
    /// <param name="value">What it holds.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("CHORDLY_LIVE_SERVER_AFK_TIMEOUT", "12345")]
    [InlineData("CHORDLY_LIVE_GUILD_ID", "my server")]
    [InlineData("CHORDLY_LIVE_MEMBER_TOKEN", "not a token")]
    [InlineData("CHORDLY_LIVE_BAN_USER_ID", "somebody")]
    public async Task A_bad_variable_is_named_and_nothing_is_asked(string variable, string value)
    {
        var fake = new LiveRestoreFake();

        var refused = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync((variable, value)));

        Assert.Empty(fake.Handler.Requests);
        Assert.Contains(variable, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>Without the server's ID or the token there is nothing to restore.</summary>
    /// <param name="variable">The variable that is missing.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("CHORDLY_LIVE_GUILD_ID")]
    [InlineData("CHORDLY_DISCORD_TOKEN")]
    public async Task The_server_and_the_token_are_needed(string variable)
    {
        var fake = new LiveRestoreFake();

        await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync((variable, null)));

        Assert.Empty(fake.Handler.Requests);
    }

    /// <summary>A refusal keeps nothing else from being put back, and what is left is said without names or IDs.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_refusal_does_not_stop_the_rest()
    {
        var fake = new LiveRestoreFake();
        fake.Server["verification_level"] = 0;
        fake.Server["public_updates_channel_id"] = LiveRestoreFake.Rules;
        fake.Server["afk_timeout"] = 60;
        fake.Lists[$"/guilds/{LiveRestoreFake.Guild}/channels"].Add((JsonNode)LiveRestoreFake.Channel("6", "chordly-live-text"));
        fake.Refuse = request => request.Body?.Contains("public_updates_channel_id", StringComparison.Ordinal) == true ? 50013 : null;

        var result = await fake.RunAsync(("VERIFICATION_LEVEL", "low"), ("UPDATES_CHANNEL", "general"), ("AFK_TIMEOUT", "300"));

        Assert.Equal(["a channel of the live test", "the server's afk timeout", "the server's verification level"], result.Changed);
        Assert.Equal(["the server's public updates channel: HTTP 403, Discord error 50013"], result.Left);
        Assert.Equal(LiveRestore.Rounds, fake.Writes.Count(write => write == $"PATCH /guilds/{LiveRestoreFake.Guild}") - 2);
        Assert.All(s_secrets, secret => Assert.DoesNotContain(secret, result.Report(), StringComparison.Ordinal));
    }

    /// <summary>A change that fails once is made in the next round.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_change_is_tried_again()
    {
        var fake = new LiveRestoreFake();
        fake.Server["name"] = "Test server chordly-live";
        var refusals = 0;
        fake.Refuse = request => request.Method == HttpMethod.Patch && refusals++ == 0 ? 0 : null;

        var result = await fake.RunAsync();

        Assert.Empty(result.Left);
        Assert.Equal("Test server", (string?)fake.Server["name"]);
    }

    /// <summary>A part that cannot be read is said to be so, and the other parts are still put back.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_part_that_cannot_be_read_is_reported()
    {
        var fake = new LiveRestoreFake();
        fake.Server["name"] = "Test server chordly-live";
        fake.Refuse = request => request.PathAndQuery.EndsWith("/templates", StringComparison.Ordinal) ? 50001 : null;

        var result = await fake.RunAsync();

        Assert.Equal(["templates could not be looked at (HTTP 403, Discord error 50001)"], result.Left);
        Assert.Equal(["the server's name"], result.Changed);
    }

    /// <summary>A failure nothing foresaw is told by its kind, as its message can name the server.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task An_unforeseen_failure_says_only_what_kind_it_was()
    {
        var fake = new LiveRestoreFake();
        fake.Handler.Override = _ => throw new HttpRequestException($"https://discord.com/api/v10/guilds/{LiveRestoreFake.Guild} did not answer");

        var stopped = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync());

        Assert.Equal("The restore stopped: HttpRequestException", stopped.Message);
    }
}
