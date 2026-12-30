using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>Each of the server's settings is put back.</summary>
public class LiveRestoreServerTests
{
    private static readonly string s_server = $"/guilds/{LiveRestoreFake.Guild}";

    /// <summary>The settings on the server itself, one request each.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_settings_are_put_back()
    {
        var fake = new LiveRestoreFake();
        fake.Server["name"] = "Changed chordly-live";
        fake.Server["description"] = null;
        fake.Server["verification_level"] = 4;
        fake.Server["default_message_notifications"] = 0;
        fake.Server["explicit_content_filter"] = 0;
        fake.Server["preferred_locale"] = "de";
        fake.Server["afk_timeout"] = 60;
        fake.Server["premium_progress_bar_enabled"] = true;
        fake.Server["system_channel_flags"] = 64 + 3;
        fake.Server["system_channel_id"] = LiveRestoreFake.Rules;
        fake.Server["safety_alerts_channel_id"] = LiveRestoreFake.General;
        fake.Server["afk_channel_id"] = null;

        var result = await fake.RunAsync(
            ("NAME", "Test server"), ("DESCRIPTION", "A place to test"), ("VERIFICATION_LEVEL", "low"), ("NOTIFICATIONS", "only_mentions"),
            ("CONTENT_FILTER", "all_members"), ("LOCALE", "en-US"), ("AFK_TIMEOUT", "300"), ("BOOST_BAR", "false"), ("SYSTEM_CHANNEL_FLAGS", "none"),
            ("SYSTEM_CHANNEL", "general"), ("SAFETY_ALERTS_CHANNEL", "none"), ("AFK_CHANNEL", "lounge"));

        Assert.Empty(result.Left);
        Assert.Equal(12, result.Changed.Count);
        Assert.Equal(12, fake.Writes.Count);
        Assert.Equal("Test server", (string?)fake.Server["name"]);
        Assert.Equal("A place to test", (string?)fake.Server["description"]);
        Assert.Equal(1, (int?)fake.Server["verification_level"]);
        Assert.Equal(1, (int?)fake.Server["default_message_notifications"]);
        Assert.Equal(2, (int?)fake.Server["explicit_content_filter"]);
        Assert.Equal("en-US", (string?)fake.Server["preferred_locale"]);
        Assert.Equal(300, (int?)fake.Server["afk_timeout"]);
        Assert.False((bool?)fake.Server["premium_progress_bar_enabled"]);
        Assert.Equal(64, (int?)fake.Server["system_channel_flags"]); // a bit with no word stays
        Assert.Equal(LiveRestoreFake.General, (string?)fake.Server["system_channel_id"]);
        Assert.Null(fake.Server["safety_alerts_channel_id"]);
        Assert.Equal(LiveRestoreFake.Lounge, (string?)fake.Server["afk_channel_id"]);
    }

    /// <summary>With no name or description given, the test's mark still comes off them.</summary>
    /// <param name="name">The server's name.</param>
    /// <param name="description">The server's description.</param>
    /// <param name="nameAfter">The name afterwards.</param>
    /// <param name="descriptionAfter">The description afterwards.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("Mine chordly-live", "About chordly-live", "Mine", "About")]
    [InlineData("chordly-live", "chordly-live", "chordly-live", null)]
    [InlineData("Not-chordly-live", "chordly-live is tested here", "Not-chordly-live", "chordly-live is tested here")]
    public async Task The_mark_is_taken_off_without_a_value(string name, string description, string nameAfter, string? descriptionAfter)
    {
        var fake = new LiveRestoreFake();
        fake.Server["name"] = name;
        fake.Server["description"] = description;

        var result = await fake.RunAsync();

        Assert.Empty(result.Left);
        Assert.Equal(nameAfter, (string?)fake.Server["name"]);
        Assert.Equal(descriptionAfter, (string?)fake.Server["description"]);
    }

    /// <summary>A channel name that no channel has, or two have, is reported and not sent.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_name_that_is_not_one_channel_is_not_sent()
    {
        var fake = new LiveRestoreFake();
        var channels = fake.Lists[s_server + "/channels"];
        channels.Add((JsonNode)LiveRestoreFake.Channel("7", "twin"));
        channels.Add((JsonNode)LiveRestoreFake.Channel("8", "twin"));

        var result = await fake.RunAsync(("SYSTEM_CHANNEL", "twin"), ("AFK_CHANNEL", "general"), ("WIDGET_CHANNEL", "gone"), ("ONBOARDING_CHANNELS", "general,gone"));

        Assert.Empty(fake.Writes);
        Assert.Equal(4, result.Left.Count);
        Assert.All(
            ["SYSTEM_CHANNEL", "AFK_CHANNEL", "WIDGET_CHANNEL", "ONBOARDING_CHANNELS"],
            variable => Assert.Contains(result.Left, left => left.Contains(LiveRestoreValues.Prefix + variable + ",", StringComparison.Ordinal)));
        Assert.DoesNotContain("twin", result.Report(), StringComparison.Ordinal);
        Assert.DoesNotContain("gone", result.Report(), StringComparison.Ordinal);
    }

    /// <summary>The widget and onboarding are changed in one request each, with only what differs.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_widget_and_onboarding_are_put_back()
    {
        var fake = new LiveRestoreFake();
        fake.Widget["enabled"] = true;
        fake.Widget["channel_id"] = LiveRestoreFake.Rules;
        fake.Onboarding["enabled"] = true;
        fake.Onboarding["mode"] = 1;
        fake.Onboarding["default_channel_ids"] = new JsonArray(LiveRestoreFake.Rules);

        var result = await fake.RunAsync(
            ("WIDGET", "false"), ("WIDGET_CHANNEL", "general"), ("ONBOARDING", "false"), ("ONBOARDING_MODE", "default"), ("ONBOARDING_CHANNELS", "general,rules"));

        Assert.Empty(result.Left);
        Assert.Equal([$"PATCH {s_server}/widget", $"PUT {s_server}/onboarding"], fake.Writes);
        Assert.False((bool?)fake.Widget["enabled"]);
        Assert.Equal(LiveRestoreFake.General, (string?)fake.Widget["channel_id"]);
        Assert.False((bool?)fake.Onboarding["enabled"]);
        Assert.Equal(0, (int?)fake.Onboarding["mode"]);
        Assert.Equal([LiveRestoreFake.General, LiveRestoreFake.Rules], fake.Onboarding["default_channel_ids"]!.AsArray().Select(id => (string?)id));
    }

    /// <summary>The welcome screen comes back with its channels, a server emoji among them, and is switched on or off.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_welcome_screen_is_put_back()
    {
        var fake = new LiveRestoreFake();
        fake.Lists[s_server + "/emojis"].Add((JsonNode)new JsonObject { ["id"] = "9", ["name"] = "wave" });
        fake.Welcome["description"] = "Changed by the live test";
        (string, string?)[] wanted =
            [("WELCOME_SCREEN", "true"), ("WELCOME_DESCRIPTION", "Welcome"), ("WELCOME_CHANNELS", "general | Say hello | :wave:\nrules | Read this | 📜")];

        var first = await fake.RunAsync(wanted);
        var second = await fake.RunAsync(wanted);

        Assert.Empty(first.Left);
        Assert.Empty(second.Changed);
        Assert.Equal([$"PATCH {s_server}/welcome-screen"], fake.Writes);
        Assert.Equal("Welcome", (string?)fake.Welcome["description"]);
        Assert.Equal("9", (string?)fake.Welcome["welcome_channels"]![0]!["emoji_id"]);
        Assert.Equal("📜", (string?)fake.Welcome["welcome_channels"]![1]!["emoji_name"]);
        Assert.Contains("WELCOME_SCREEN_ENABLED", fake.Server["features"]!.AsArray().Select(feature => (string?)feature));
    }

    /// <summary>A welcome screen channel that cannot be looked up keeps the list from being sent, and not the rest.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_welcome_channel_that_is_not_there_is_reported()
    {
        var fake = new LiveRestoreFake();
        fake.Welcome["description"] = "Changed by the live test";

        var result = await fake.RunAsync(("WELCOME_DESCRIPTION", "Welcome"), ("WELCOME_CHANNELS", "general | Say hello | :nothing:"));

        Assert.Equal("Welcome", (string?)fake.Welcome["description"]);
        Assert.Contains("CHORDLY_LIVE_SERVER_WELCOME_CHANNELS", Assert.Single(result.Left), StringComparison.Ordinal);
    }

    /// <summary>A refused rules channel is tried again with the bot allowed to write there, which is then taken away.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_rules_channel_comes_back_when_the_bot_cannot_write_there()
    {
        var fake = new LiveRestoreFake();
        fake.Server["rules_channel_id"] = LiveRestoreFake.General;
        fake.Refuse = request => request.Body?.Contains("rules_channel_id", StringComparison.Ordinal) == true
            && (fake.Lists[s_server + "/channels"][1]!["permission_overwrites"]!.AsArray().Count == 0) ? 50013 : null;

        var result = await fake.RunAsync(("RULES_CHANNEL", "rules"));

        Assert.Empty(result.Left);
        Assert.Equal(LiveRestoreFake.Rules, (string?)fake.Server["rules_channel_id"]);
        Assert.Empty(fake.Lists[s_server + "/channels"][1]!["permission_overwrites"]!.AsArray());
        Assert.Equal($"DELETE /channels/{LiveRestoreFake.Rules}/permissions/{LiveRestoreFake.Bot}", fake.Writes[^1]);
    }

    /// <summary>A permission a killed run left the bot in the rules channel is taken away, and any other is not.</summary>
    /// <param name="allow">What the bot is allowed there.</param>
    /// <param name="removed">Whether it is taken away.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("2048", true)]
    [InlineData("3072", false)]
    public async Task A_left_permission_in_the_rules_channel_is_taken_away(string allow, bool removed)
    {
        var fake = new LiveRestoreFake();
        var overwrites = fake.Lists[s_server + "/channels"][1]!["permission_overwrites"]!.AsArray();
        overwrites.Add((JsonNode)new JsonObject { ["id"] = LiveRestoreFake.Text(LiveRestoreFake.Bot), ["type"] = 1, ["allow"] = allow, ["deny"] = "0" });

        await fake.RunAsync();

        Assert.Equal(removed ? 0 : 1, overwrites.Count);
    }

    /// <summary>A picture is sent only when Discord keeps another one, and <c>none</c> removes it.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Pictures_are_put_back()
    {
        var fake = new LiveRestoreFake();
        var icon = LiveFiles.Png(2);
        byte[] splash = Convert.FromBase64String(LiveFiles.Png(3).Split(',')[1]);
        fake.SetPicture("icon", Convert.FromBase64String(LiveFiles.Png(4).Split(',')[1]));
        fake.SetPicture("splash", splash);
        fake.SetPicture("banner", splash);

        var result = await fake.RunAsync(("ICON", icon), ("SPLASH", Convert.ToBase64String(splash)), ("BANNER", "none"));

        Assert.Empty(result.Left);
        Assert.Equal(["the server's banner", "the server's icon"], result.Changed);
        Assert.Equal(2, fake.Writes.Count);
        Assert.Equal(icon, "data:image/png;base64," + Convert.ToBase64String(fake.Pictures[(string)fake.Server["icon"]!]));
        Assert.Null(fake.Server["banner"]);
    }

    /// <summary>A picture Discord keeps in other bytes is sent once, and the report says why it will be sent again.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_picture_that_Discord_encodes_anew_is_not_a_failure()
    {
        var fake = new LiveRestoreFake { Keep = bytes => [.. bytes, 0] };

        var result = await fake.RunAsync(("ICON", LiveFiles.Png(2)));

        Assert.Empty(result.Left);
        Assert.Single(fake.Writes);
        Assert.Contains("::warning::Discord keeps the server's icon in other bytes", result.Report(), StringComparison.Ordinal);
    }

    /// <summary>A picture Discord drops, for want of a perk, is left and said so.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_picture_Discord_drops_is_reported()
    {
        var fake = new LiveRestoreFake();
        fake.Refuse = request => request.Body?.Contains("banner", StringComparison.Ordinal) == true ? 50101 : null;

        var result = await fake.RunAsync(("BANNER", LiveFiles.Png(2)));

        Assert.Equal(["the server's banner: HTTP 403, Discord error 50101"], result.Left);
    }

    /// <summary>A running pause is lifted; one that has run out is nothing to lift.</summary>
    /// <param name="hours">How far from now the pause ends.</param>
    /// <param name="sent">How many requests that takes.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(-1, 0)]
    public async Task A_running_pause_is_lifted(int hours, int sent)
    {
        var fake = new LiveRestoreFake();
        fake.Server["incidents_data"] = new JsonObject { ["invites_disabled_until"] = DateTimeOffset.UtcNow.AddHours(hours).ToString("o"), ["dms_disabled_until"] = null };

        var result = await fake.RunAsync(("PAUSES", "none"));

        Assert.Empty(result.Left);
        Assert.Equal(sent, fake.Writes.Count);
    }

    /// <summary>The mark comes off the end of a text only.</summary>
    [Fact]
    public void Unmarked_keeps_what_is_not_the_mark()
    {
        Assert.Null(LiveRestoreServer.Unmarked(null));
        Assert.Equal("Name", LiveRestoreServer.Unmarked("Name chordly-live"));
        Assert.Equal("Namechordly-live", LiveRestoreServer.Unmarked("Namechordly-live"));
    }
}
