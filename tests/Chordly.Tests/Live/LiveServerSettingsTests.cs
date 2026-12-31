using System.Net;
using System.Text.Json.Nodes;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

public class LiveServerSettingsTests
{
    [Theory]
    [InlineData("Test server", "Test server")]
    [InlineData("Test server chordly-live", "Test server")]
    [InlineData("chordly-live", null)]
    [InlineData(" chordly-live", null)]
    [InlineData("Testchordly-live", "Testchordly-live")]
    [InlineData(null, null)]
    public void What_a_killed_run_left_at_the_end_is_taken_off(string? text, string? expected)
        => Assert.Equal(expected, LiveServerSettings.Unmarked(text));

    [Theory]
    [InlineData("Test server", 100, "Test server chordly-live")]
    [InlineData(null, 100, " chordly-live")]
    [InlineData("0123456789", 20, "0123456 chordly-live")]
    public void A_marked_text_stays_within_the_limit(string? text, int limit, string expected)
        => Assert.Equal(expected, LiveServerSettings.Marked(text, limit));

    [Fact]
    public void Only_changed_fields_are_sent_back_with_their_old_values()
    {
        var before = Parse("""{"name":"Old","topic":null,"channels":["1","2"],"same":3}""");
        var now = Parse("""{"name":"New","topic":"x","channels":["1"],"same":3,"extra":true}""");

        var changed = LiveServerSettings.Changed(before, now, ["name", "topic", "channels", "same", "extra"]);

        Assert.Equal("""{"name":"Old","topic":null,"channels":["1","2"],"extra":null}""", changed.ToJsonString());
    }

    [Theory]
    [InlineData("""{"incidents_data":null}""", null)]
    [InlineData("""{"incidents_data":{"invites_disabled_until":"2026-12-30T11:00:00+00:00","dms_disabled_until":null}}""", null)]
    [InlineData("""{"incidents_data":{"invites_disabled_until":"2026-12-30T13:00:00+00:00","dms_disabled_until":null}}""", "2026-12-30T13:00:00+00:00")]
    public void A_pause_that_has_run_out_is_none(string guild, string? invites)
        => Assert.Equal(invites, LiveJson.Text(LiveServerSettings.PausesOf(Parse(guild), new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero)), "invites_disabled_until"));

    [Fact]
    public async Task Every_part_is_put_back_as_it_was()
    {
        var fake = new LiveServerFake() { MayWriteInRules = true };
        using var rest = fake.Discord.CreateClient();
        var settings = await LiveServerSettings.ReadAsync(rest, GuildId);
        fake.Guild["name"] = "Changed";
        fake.Guild["icon"] = "a-hash";
        fake.Guild["rules_channel_id"] = "555000000000000009";
        fake.Guild["incidents_data"] = new JsonObject { ["invites_disabled_until"] = DateTimeOffset.UtcNow.AddHours(1).ToString("o"), ["dms_disabled_until"] = null };
        fake.Guild["features"] = new JsonArray("COMMUNITY");
        fake.Widget["enabled"] = true;
        fake.Welcome["description"] = "Changed";
        fake.Onboarding["mode"] = 1;

        Assert.Empty(await settings.RestoreAsync(TimeSpan.Zero));

        Assert.Equal("Test Guild", LiveJson.Text(fake.Guild, "name"));
        Assert.Null(fake.Guild["icon"]);
        Assert.Equal("555000000000000001", LiveJson.Text(fake.Guild, "rules_channel_id"));
        Assert.Null(LiveJson.At(fake.Guild, "incidents_data.invites_disabled_until"));
        Assert.Contains("WELCOME_SCREEN_ENABLED", fake.Guild["features"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("false", LiveJson.Text(fake.Widget, "enabled"));
        Assert.Equal("Hello", LiveJson.Text(fake.Welcome, "description"));
        Assert.Equal("0", LiveJson.Text(fake.Onboarding, "mode"));
    }

    [Fact]
    public async Task An_edit_with_a_limit_that_lasts_for_hours_is_not_waited_for_and_the_rest_is_put_back()
    {
        var fake = new LiveServerFake();
        using var rest = fake.Discord.CreateClient();
        var settings = await LiveServerSettings.ReadAsync(rest, GuildId);
        settings.Patience = TimeSpan.FromSeconds(1);
        fake.Welcome["description"] = "Changed";
        fake.Onboarding["mode"] = 1;

        var left = await RestoreWithLimitAsync(fake, settings, HttpMethod.Patch, "/welcome-screen");

        Assert.Contains("welcome screen description", left);
        Assert.Equal("0", LiveJson.Text(fake.Onboarding, "mode"));
    }

    [Fact]
    public async Task A_read_with_a_limit_that_lasts_for_hours_is_not_waited_for()
    {
        var fake = new LiveServerFake();
        using var rest = fake.Discord.CreateClient();
        var settings = await LiveServerSettings.ReadAsync(rest, GuildId);
        settings.Patience = TimeSpan.FromSeconds(1);

        var left = await RestoreWithLimitAsync(fake, settings, HttpMethod.Get, "/onboarding");

        Assert.Contains("could not be read", Assert.Single(left), StringComparison.Ordinal);
    }

    /// <summary>Puts the settings back while Discord takes no more of one request for an hour, and checks that it was asked only once.</summary>
    private static async Task<List<string>> RestoreWithLimitAsync(LiveServerFake fake, LiveServerSettings settings, HttpMethod method, string part)
    {
        var answer = fake.Discord.Override!;
        var asked = 0;
        fake.Discord.Override = request =>
        {
            if (request.Method != method || !request.PathAndQuery.EndsWith(part, StringComparison.Ordinal))
            {
                return answer(request);
            }

            asked++;
            return LiveServerFake.Limited(HttpStatusCode.TooManyRequests, left: 0);
        };

        var left = await settings.RestoreAsync(TimeSpan.Zero).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal(1, asked);
        return left;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_icon_that_was_there_is_put_back_only_when_it_was_kept_and_never_holds_up_the_rest(bool kept)
    {
        const string Original = "data:image/png;base64,AAAA";
        var fake = new LiveServerFake();
        fake.Guild["icon"] = LiveServerFake.HashOf(Original);
        using var rest = fake.Discord.CreateClient();
        var settings = await LiveServerSettings.ReadAsync(rest, GuildId);
        settings.Icon = kept ? Original : null;
        fake.Guild["icon"] = "the-hash-of-another";
        fake.Guild["name"] = "Changed";

        var left = await settings.RestoreAsync(TimeSpan.Zero);

        Assert.Equal(kept ? [] : ["icon"], left);
        Assert.Equal(kept ? LiveServerFake.HashOf(Original) : "the-hash-of-another", LiveJson.Text(fake.Guild, "icon"));
        Assert.Equal("Test Guild", LiveJson.Text(fake.Guild, "name"));
    }

    [Fact]
    public async Task Nothing_is_sent_when_nothing_changed()
    {
        var fake = new LiveServerFake();
        using var rest = fake.Discord.CreateClient();
        var settings = await LiveServerSettings.ReadAsync(rest, GuildId);

        Assert.Empty(await settings.RestoreAsync(TimeSpan.Zero));

        Assert.All(fake.Discord.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public async Task A_part_that_cannot_be_put_back_is_named_and_the_others_are_still_put_back()
    {
        var fake = new LiveServerFake();
        using var rest = fake.Discord.CreateClient();
        var settings = await LiveServerSettings.ReadAsync(rest, GuildId);
        fake.Guild["name"] = "Changed";
        fake.Onboarding["mode"] = 1;
        fake.Refused[$"PATCH /guilds/{GuildId}"] = (HttpStatusCode.Forbidden, FakeDiscordHandler.Error(50013, "Missing Permissions"));

        var left = await settings.RestoreAsync(TimeSpan.Zero);

        Assert.Equal("name", left[0]);
        Assert.StartsWith("server: ", left[1], StringComparison.Ordinal);
        Assert.Equal(2, left.Count);
        Assert.Equal("0", LiveJson.Text(fake.Onboarding, "mode"));
    }

    [Fact]
    public async Task A_rules_channel_that_is_refused_does_not_hold_up_the_other_settings()
    {
        var fake = new LiveServerFake();
        using var rest = fake.Discord.CreateClient();
        var settings = await LiveServerSettings.ReadAsync(rest, GuildId);
        fake.Guild["name"] = "Changed";
        fake.Guild["rules_channel_id"] = "555000000000000009";

        var left = await settings.RestoreAsync(TimeSpan.Zero);

        Assert.Equal("rules_channel_id", left[0]);
        Assert.StartsWith("rules channel: ", left[1], StringComparison.Ordinal);
        Assert.Equal(2, left.Count);
        Assert.Equal("Test Guild", LiveJson.Text(fake.Guild, "name"));
    }

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();
}
