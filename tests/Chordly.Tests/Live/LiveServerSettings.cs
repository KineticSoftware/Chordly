using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The test server's own settings as they were before the run changed any, and the way back to them. Only what differs is sent, as
/// Discord gave it, and it is read once more afterwards.
/// </summary>
internal sealed class LiveServerSettings
{
    /// <summary>
    /// What the run adds to the server's name and description. A run that was killed leaves it there, and the next one takes it off.
    /// </summary>
    internal const string Mark = " chordly-live";
    private const string RulesChannel = "rules_channel_id";

    /// <summary>
    /// The server's pictures. Discord tells only their hashes and takes only the pictures themselves, so one that was there can be put
    /// back only when the run kept it.
    /// </summary>
    private static readonly string[] s_pictures = ["icon", "splash", "banner", "discovery_splash", "home_header"];

    /// <summary>The settings on the server itself.</summary>
    private static readonly string[] s_guildFields =
    [
        "name", "description", "verification_level", "default_message_notifications", "explicit_content_filter", "afk_channel_id", "afk_timeout",
        "system_channel_id", "system_channel_flags", RulesChannel, "public_updates_channel_id", "safety_alerts_channel_id",
        "preferred_locale", "premium_progress_bar_enabled", .. s_pictures,
    ];

    private readonly RestClient _rest;
    private readonly ulong _guild;

    private LiveServerSettings(RestClient rest, ulong guild, Snapshot before)
    {
        _rest = rest;
        _guild = guild;
        Before = before;
    }

    /// <summary>
    /// How long one request may take while the settings are put back. Some limits last a day, and the client library would wait for them.
    /// </summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>What was there.</summary>
    public Snapshot Before { get; }

    /// <summary>The icon that was there as a data URI, once the run is about to change it.</summary>
    public string? Icon { get; set; }

    /// <summary>The settings at one moment.</summary>
    /// <param name="Guild">The server itself.</param>
    /// <param name="Widget">Its widget's settings.</param>
    /// <param name="Welcome">Its welcome screen, with whether it is on.</param>
    /// <param name="Onboarding">Its onboarding.</param>
    /// <param name="Pauses">The pauses of invites and direct messages that have not run out.</param>
    internal sealed record Snapshot(JsonObject Guild, JsonObject Widget, JsonObject Welcome, JsonObject Onboarding, JsonObject Pauses);

    /// <summary>Whether the server has a feature.</summary>
    /// <param name="feature">Discord's name for it.</param>
    /// <returns>True when it has.</returns>
    public bool Has(string feature) => HasFeature(Before.Guild, feature);

    /// <summary>Reads the settings before anything is changed. Nothing may be changed when this fails.</summary>
    /// <param name="rest">The test bot's client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <returns>The settings.</returns>
    public static async Task<LiveServerSettings> ReadAsync(RestClient rest, ulong guild)
    {
        var now = await SnapshotAsync(rest, guild, TimeSpan.FromMinutes(1));
        foreach (var field in (string[])["name", "description"])
        {
            now.Guild[field] = Unmarked(LiveJson.Text(now.Guild, field));
        }

        return new(rest, guild, now);
    }

    /// <summary>A text without what a killed run left at its end.</summary>
    /// <param name="text">The server's name or description, or null.</param>
    /// <returns>The text, or null when nothing else is left of it.</returns>
    internal static string? Unmarked(string? text)
        => text is null || !(" " + text).EndsWith(Mark, StringComparison.Ordinal) ? text
            : text.Length > Mark.Length && text[..^Mark.Length].TrimEnd() is { Length: > 0 } rest ? rest : null;

    /// <summary>A text with the run's mark at its end, cut so that it stays within a limit.</summary>
    /// <param name="text">The text, or null.</param>
    /// <param name="limit">The most characters Discord takes.</param>
    /// <returns>The marked text.</returns>
    internal static string Marked(string? text, int limit)
    {
        var start = text ?? string.Empty;
        return (start.Length + Mark.Length > limit ? start[..(limit - Mark.Length)] : start) + Mark;
    }

    /// <summary>
    /// Puts back every setting that is not as it was, and does not stop when the run is cancelled. Each part is tried on its own, a
    /// few times, so one refusal does not keep the others from being put back. All parts are read first, though: when one cannot be read, none is put back.
    /// </summary>
    /// <param name="pause">How long to wait before another try.</param>
    /// <returns>The settings that could not be put back; empty when all is as it was.</returns>
    public async Task<List<string>> RestoreAsync(TimeSpan pause)
    {
        List<string> left = [];
        for (var tries = 0; tries < 3; tries++)
        {
            if (tries > 0)
            {
                await Task.Delay(pause, CancellationToken.None);
            }

            try
            {
                left = await RestoreOnceAsync();
            }
            catch (Exception e) when (e is RestException or RestRateLimitedException or HttpRequestException or OperationCanceledException)
            {
                left = ["the settings could not be read: " + e.Message];
            }

            if (left.Count == 0)
            {
                break;
            }
        }

        return left;
    }

    /// <summary>The fields of a part that are no longer as they were, with the old values: what to send to put them back.</summary>
    /// <param name="before">The part as it was.</param>
    /// <param name="now">The part as it is.</param>
    /// <param name="fields">The fields to look at.</param>
    /// <returns>The old values of the changed fields; a field that was missing is sent as <c>null</c>.</returns>
    internal static JsonObject Changed(JsonObject before, JsonObject now, IEnumerable<string> fields)
    {
        JsonObject changed = [];
        foreach (var field in fields)
        {
            if (!JsonNode.DeepEquals(before[field], now[field]))
            {
                changed[field] = before[field]?.DeepClone();
            }
        }

        return changed;
    }

    /// <summary>The pauses that have not run out. One that has is the same as none, and Discord does not take it back.</summary>
    /// <param name="guild">The server as Discord sent it.</param>
    /// <param name="now">The time.</param>
    /// <returns>Both times, or <c>null</c> for no pause.</returns>
    internal static JsonObject PausesOf(JsonObject guild, DateTimeOffset now)
    {
        JsonObject pauses = [];
        foreach (var field in (string[])["invites_disabled_until", "dms_disabled_until"])
        {
            var until = LiveJson.Text(guild, "incidents_data." + field);
            pauses[field] = until is not null && DateTimeOffset.Parse(until, CultureInfo.InvariantCulture) > now ? until : null;
        }

        return pauses;
    }

    private static bool HasFeature(JsonObject guild, string feature)
        => (guild["features"] as JsonArray)?.Any(each => each?.GetValue<string>() == feature) == true;

    /// <summary>Sends the old values of whatever changed, then reads everything again.</summary>
    /// <returns>What is still not as it was.</returns>
    private async Task<List<string>> RestoreOnceAsync()
    {
        List<string> refused = [];
        var now = await SnapshotAsync(_rest, _guild, Patience);

        // The rules channel goes on its own: Discord refuses it when the bot cannot write in it, and would refuse the rest of the body with it.
        await PutBackAsync("server", HttpMethod.Patch, $"/guilds/{_guild}", Changed(Before.Guild, now.Guild, s_guildFields.Except([RulesChannel, .. s_pictures])));
        await PutBackAsync("rules channel", HttpMethod.Patch, $"/guilds/{_guild}", Changed(Before.Guild, now.Guild, [RulesChannel]));
        foreach (var picture in s_pictures)
        {
            var old = Changed(Before.Guild, now.Guild, [picture]);
            if (old[picture] is not null)
            {
                old = picture == "icon" && Icon is not null ? new JsonObject { [picture] = Icon } : []; // one that was not kept stays on the list of what is left
            }

            await PutBackAsync(picture, HttpMethod.Patch, $"/guilds/{_guild}", old);
        }

        await PutBackAsync("widget", HttpMethod.Patch, $"/guilds/{_guild}/widget", Changed(Before.Widget, now.Widget, Names(Before.Widget)));
        await PutBackAsync("welcome screen", HttpMethod.Patch, $"/guilds/{_guild}/welcome-screen", Changed(Before.Welcome, now.Welcome, Names(Before.Welcome)));
        await PutBackAsync("onboarding", HttpMethod.Put, $"/guilds/{_guild}/onboarding", Changed(Before.Onboarding, now.Onboarding, Names(Before.Onboarding)));

        // Both pauses go in one body, as this route replaces them together.
        if (Changed(Before.Pauses, now.Pauses, Names(Before.Pauses)).Count > 0)
        {
            await PutBackAsync("pauses", HttpMethod.Put, $"/guilds/{_guild}/incident-actions", PausesOf(new JsonObject { ["incidents_data"] = Before.Pauses.DeepClone() }, DateTimeOffset.UtcNow));
        }

        var after = await SnapshotAsync(_rest, _guild, Patience);
        List<string> left =
        [
            .. Names(Changed(Before.Guild, after.Guild, s_guildFields)),
            .. Names(Changed(Before.Widget, after.Widget, Names(Before.Widget))).Select(name => "widget " + name),
            .. Names(Changed(Before.Welcome, after.Welcome, Names(Before.Welcome))).Select(name => "welcome screen " + name),
            .. Names(Changed(Before.Onboarding, after.Onboarding, Names(Before.Onboarding))).Select(name => "onboarding " + name),
            .. Names(Changed(PausesOf(new JsonObject { ["incidents_data"] = Before.Pauses.DeepClone() }, DateTimeOffset.UtcNow), after.Pauses, Names(Before.Pauses))),
        ];
        foreach (var feature in (string[])["COMMUNITY", "MEMBER_VERIFICATION_GATE_ENABLED"])
        {
            if (HasFeature(Before.Guild, feature) != HasFeature(after.Guild, feature))
            {
                left.Add("feature " + feature);
            }
        }

        return left.Count == 0 ? left : [.. left, .. refused];

        async Task PutBackAsync(string part, HttpMethod method, FormattableString route, JsonObject body)
        {
            if (body.Count == 0)
            {
                return;
            }

            try
            {
                using CancellationTokenSource limit = new(Patience);
                await RawRest.SendAsync(_rest, method, route, body, properties: null, limit.Token);
            }
            catch (Exception e) when (e is RestException or RestRateLimitedException or HttpRequestException or OperationCanceledException)
            {
                refused.Add($"{part}: {e.Message}");
            }
        }
    }

    private static IEnumerable<string> Names(JsonObject part) => part.Select(field => field.Key);

    private static async Task<Snapshot> SnapshotAsync(RestClient rest, ulong guild, TimeSpan patience)
    {
        using CancellationTokenSource limit = new(patience);
        var server = await ObjectAsync($"/guilds/{guild}");
        var widget = await ObjectAsync($"/guilds/{guild}/widget");
        var welcome = await ObjectAsync($"/guilds/{guild}/welcome-screen");
        var onboarding = await ObjectAsync($"/guilds/{guild}/onboarding");

        // Discord does not say in the welcome screen whether it is on; a feature of the server does.
        var screen = Only(welcome, "description", "welcome_channels");
        screen["enabled"] = HasFeature(server, "WELCOME_SCREEN_ENABLED");
        return new(
            server, Only(widget, "enabled", "channel_id"), screen, Only(onboarding, "enabled", "mode", "default_channel_ids"), PausesOf(server, DateTimeOffset.UtcNow));

        async Task<JsonObject> ObjectAsync(FormattableString route)
            => await RawRest.GetAsync(rest, route, limit.Token) as JsonObject
                ?? throw new HttpRequestException("Discord sent an empty answer.");
    }

    private static JsonObject Only(JsonObject from, params string[] fields)
    {
        JsonObject kept = [];
        foreach (var field in fields)
        {
            kept[field] = from[field]?.DeepClone();
        }

        return kept;
    }
}
