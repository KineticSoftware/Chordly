using System.Globalization;
using System.Text.Json.Nodes;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The server's own settings that the live test changes, compared with what <see cref="LiveRestoreValues"/> wants. Each is read
/// and sent on its own, only when it differs, so that one refusal keeps nothing else from being put back. Without a value only
/// what the test is sure to have left is taken off: its mark on the name and description, and the permission it gives the bot in
/// the rules channel.
/// </summary>
/// <param name="discord">The test bot.</param>
/// <param name="guild">ID of the server.</param>
/// <param name="bot">ID of the test bot.</param>
/// <param name="values">How the server should be set up.</param>
/// <param name="warnings">Where warnings go.</param>
internal sealed class LiveRestoreServer(LiveRestoreDiscord discord, ulong guild, ulong bot, LiveRestoreValues values, ISet<string> warnings)
{
    /// <summary>What the live test adds to the end of the server's name and description.</summary>
    internal const string Mark = "chordly-live";

    private const int TextType = 0, VoiceType = 2, CategoryType = 4, NewsType = 5;

    private const string SendMessages = "2048";

    private const string RulesField = "rules_channel_id";

    /// <summary>The CDN folder of each picture.</summary>
    private static readonly Dictionary<string, string> s_folders = new(StringComparer.Ordinal)
    {
        ["icon"] = "icons",
        ["splash"] = "splashes",
        ["banner"] = "banners",
        ["discovery_splash"] = "discovery-splashes",
        ["home_header"] = "home-headers",
    };

    /// <summary>The hash Discord gave each picture that this restore uploaded.</summary>
    private readonly Dictionary<string, string> _uploaded = new(StringComparer.Ordinal);

    /// <summary>The parts, in the order they are put right.</summary>
    /// <returns>The parts.</returns>
    public IEnumerable<LivePart> Parts()
    {
        yield return new("the server's settings", SettingsAsync);
        yield return new("the server's channel settings", ChannelSettingsAsync);
        foreach (var field in values.Pictures.Keys)
        {
            yield return new("the server's " + Words(field), () => PictureAsync(field));
        }

        yield return new("the widget", WidgetAsync);
        yield return new("the welcome screen", WelcomeScreenAsync);
        yield return new("onboarding", OnboardingAsync);
        yield return new("the pauses", PausesAsync);
        yield return new("the rules channel's permissions", RulesPermissionAsync);
    }

    /// <summary>A name or description without what a live run left at its end.</summary>
    /// <param name="text">The text, or null.</param>
    /// <returns>The text, or null when nothing else is left of it.</returns>
    internal static string? Unmarked(string? text)
        => text == Mark ? null
            : text is not null && text.EndsWith(" " + Mark, StringComparison.Ordinal) ? text[..^Mark.Length].TrimEnd()
            : text;

    /// <summary>Whether a time Discord gave is still to come.</summary>
    /// <param name="time">The time, or null.</param>
    /// <returns>True when it is.</returns>
    internal static bool IsAhead(string? time)
        => time is not null && DateTimeOffset.Parse(time, CultureInfo.InvariantCulture) > DateTimeOffset.UtcNow;

    /// <summary>A setting as it is called in the report.</summary>
    /// <param name="field">Discord's name for it.</param>
    /// <returns>The words.</returns>
    private static string Words(string field)
        => field.EndsWith("_id", StringComparison.Ordinal) ? field[..^3].Replace('_', ' ') : field.Replace('_', ' ');

    /// <summary>The settings that are one value each.</summary>
    /// <returns>A change for each that differs.</returns>
    private async Task<IReadOnlyList<LiveFix>> SettingsAsync()
    {
        var server = await discord.ObjectAsync($"/guilds/{guild}");
        List<LiveFix> found = [];
        foreach (var (field, value) in values.Texts)
        {
            if ((string?)server[field] != value)
            {
                found.Add(Setting(field, value));
            }
        }

        foreach (var field in (string[])["name", "description"])
        {
            var text = (string?)server[field];
            var unmarked = Unmarked(text);

            // A server cannot be without a name, so one that is the mark alone stays.
            if (!values.Texts.ContainsKey(field) && text != unmarked && (unmarked is not null || field != "name"))
            {
                found.Add(Setting(field, unmarked));
            }
        }

        foreach (var (field, value) in values.Numbers)
        {
            var now = (int?)server[field] ?? 0;

            // Only the bits that have a word are compared and changed.
            var wanted = field == "system_channel_flags" ? (now & ~63) | value : value;
            if (now != wanted)
            {
                found.Add(Setting(field, wanted));
            }
        }

        if (values.BoostBar is { } bar && ((bool?)server["premium_progress_bar_enabled"] ?? false) != bar.Value)
        {
            found.Add(Setting("premium_progress_bar_enabled", bar.Value));
        }

        return found;
    }

    /// <summary>A change of one field of the server.</summary>
    /// <param name="field">Discord's name for it.</param>
    /// <param name="value">What it should be.</param>
    /// <returns>The change.</returns>
    private LiveFix Setting(string field, JsonNode? value)
        => new("the server's " + Words(field), () => PatchServerAsync(field, value));

    /// <summary>Changes one field of the server.</summary>
    /// <param name="field">Discord's name for it.</param>
    /// <param name="value">What it should be.</param>
    /// <returns>Discord's answer.</returns>
    private Task<JsonNode?> PatchServerAsync(string field, JsonNode? value)
        => discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}", new JsonObject { [field] = value?.DeepClone() });

    /// <summary>
    /// The channels the server points at. The updates channel is compared like the rest and only sent when it differs: Discord
    /// refuses it to a bot without Administrator.
    /// </summary>
    /// <returns>A change for each that differs.</returns>
    private async Task<IReadOnlyList<LiveFix>> ChannelSettingsAsync()
    {
        if (values.Channels.Count == 0)
        {
            return [];
        }

        var server = await discord.ObjectAsync($"/guilds/{guild}");
        var channels = await discord.ListAsync($"/guilds/{guild}/channels");
        List<LiveFix> found = [];
        foreach (var (field, name) in values.Channels)
        {
            string? id = null;
            if (name is not null && (id = Find(channels, name, field == "afk_channel_id" ? [VoiceType] : [TextType, NewsType])) is null)
            {
                found.Add(Unnamed(LiveRestoreValues.ChannelVariable(field)));
                continue;
            }

            if ((string?)server[field] != id)
            {
                found.Add(new("the server's " + Words(field), field == RulesField ? () => ChangeRulesChannelAsync(id) : () => PatchServerAsync(field, id)));
            }
        }

        return found;
    }

    /// <summary>A channel name that does not stand for one channel.</summary>
    /// <param name="variable">The variable that gives it.</param>
    /// <returns>Something only a person can put right.</returns>
    private static LiveFix Unnamed(string variable)
        => new($"a setting of {variable}, which names no channel of the right kind, or more than one");

    /// <summary>The one channel with a name.</summary>
    /// <param name="channels">The server's channels.</param>
    /// <param name="name">The name.</param>
    /// <param name="types">The kinds of channel that will do, or none for any but a category.</param>
    /// <returns>Its ID, or null when there is none or more than one.</returns>
    private static string? Find(IReadOnlyList<JsonObject> channels, string name, int[] types)
    {
        string? id = null;
        foreach (var channel in channels)
        {
            var type = (int?)channel["type"] ?? TextType;
            if ((string?)channel["name"] != name || (types.Length == 0 ? type == CategoryType : !types.Contains(type)))
            {
                continue;
            }

            if (id is not null)
            {
                return null;
            }

            id = (string?)channel["id"];
        }

        return id;
    }

    /// <summary>
    /// Points the server at its rules channel. Discord refuses one the bot cannot write in, so after a refusal the bot allows itself
    /// that for the one request and takes it away again, as the live test does.
    /// </summary>
    /// <param name="id">The channel, or null for none.</param>
    /// <returns>A task that finishes when it is done.</returns>
    private async Task ChangeRulesChannelAsync(string? id)
    {
        try
        {
            await PatchServerAsync(RulesField, id);
        }
        catch (RestException) when (id is not null)
        {
            if (await OwnOverwriteAsync(id) is not null)
            {
                throw;
            }

            await discord.SendAsync(
                HttpMethod.Put, $"/channels/{id}/permissions/{bot}", new JsonObject { ["type"] = 1, ["allow"] = SendMessages, ["deny"] = "0" });
            try
            {
                await PatchServerAsync(RulesField, id);
            }
            finally
            {
                await discord.DeleteAsync($"/channels/{id}/permissions/{bot}");
            }
        }
    }

    /// <summary>The bot's own overwrite in a channel.</summary>
    /// <param name="channel">ID of the channel.</param>
    /// <returns>The overwrite, or null when there is none.</returns>
    private async Task<JsonObject?> OwnOverwriteAsync(string channel)
    {
        var own = bot.ToString(CultureInfo.InvariantCulture);
        return ((await discord.ObjectAsync($"/channels/{channel}"))["permission_overwrites"] as JsonArray)?
            .OfType<JsonObject>().FirstOrDefault(overwrite => (string?)overwrite["id"] == own);
    }

    /// <summary>
    /// Takes away the permission a killed run left the bot in the rules channel: an overwrite of exactly Send Messages, which is
    /// what the live test adds.
    /// </summary>
    /// <returns>The deletion, when it is there.</returns>
    private async Task<IReadOnlyList<LiveFix>> RulesPermissionAsync()
    {
        string? channel = null;
        if (values.Channels.TryGetValue(RulesField, out var name) && name is not null)
        {
            channel = Find(await discord.ListAsync($"/guilds/{guild}/channels"), name, [TextType, NewsType]);
        }

        channel ??= (string?)(await discord.ObjectAsync($"/guilds/{guild}"))[RulesField];
        if (channel is null || await OwnOverwriteAsync(channel) is not { } own || (string?)own["allow"] != SendMessages || (string?)own["deny"] != "0")
        {
            return [];
        }

        return [new("the bot's own permission in the rules channel", () => discord.DeleteAsync($"/channels/{channel}/permissions/{bot}"))];
    }

    /// <summary>
    /// One picture. Discord tells only its hash, so the file it keeps is fetched and compared with the one wanted, and only another
    /// one is uploaded.
    /// </summary>
    /// <param name="field">Discord's name for the picture.</param>
    /// <returns>The change, when it differs.</returns>
    private async Task<IReadOnlyList<LiveFix>> PictureAsync(string field)
    {
        var hash = (string?)(await discord.ObjectAsync($"/guilds/{guild}"))[field];
        var wanted = values.Pictures[field];
        var what = "the server's " + Words(field);
        if (wanted is null)
        {
            return hash is null ? [] : [new(what, () => PatchServerAsync(field, null))];
        }

        if (hash is not null && (await discord.PictureAsync(s_folders[field], guild, hash)).AsSpan().SequenceEqual(wanted))
        {
            return [];
        }

        // Discord may keep an upload in other bytes. What it kept of this run's own upload is the picture wanted.
        if (hash is not null && _uploaded.GetValueOrDefault(field) == hash)
        {
            warnings.Add($"Discord keeps {what} in other bytes than given, so it is sent on every restore. Give the file Discord serves.");
            return [];
        }

        return [new(what, async () =>
        {
            var answer = await PatchServerAsync(field, LiveRestoreValues.DataUri(wanted));
            if ((string?)answer?[field] is { } kept)
            {
                _uploaded[field] = kept;
            }
        })];
    }

    /// <summary>Whether the widget is on and which channel it invites to.</summary>
    /// <returns>One change with what differs.</returns>
    private async Task<IReadOnlyList<LiveFix>> WidgetAsync()
    {
        if (values.Widget is null && values.WidgetChannel is null)
        {
            return [];
        }

        var now = await discord.ObjectAsync($"/guilds/{guild}/widget");
        List<LiveFix> found = [];
        JsonObject body = [];
        if (values.Widget is { } on && ((bool?)now["enabled"] ?? false) != on.Value)
        {
            body["enabled"] = on.Value;
        }

        if (values.WidgetChannel is { } channel)
        {
            var id = channel.Value is null ? null : Find(await discord.ListAsync($"/guilds/{guild}/channels"), channel.Value, []);
            if (channel.Value is not null && id is null)
            {
                found.Add(Unnamed(LiveRestoreValues.Prefix + "WIDGET_CHANNEL"));
            }
            else if ((string?)now["channel_id"] != id)
            {
                body["channel_id"] = id;
            }
        }

        if (body.Count > 0)
        {
            found.Add(new("the widget", () => discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}/widget", (JsonObject)body.DeepClone())));
        }

        return found;
    }

    /// <summary>The welcome screen: whether it is on, its text and its channels.</summary>
    /// <returns>One change with what differs.</returns>
    private async Task<IReadOnlyList<LiveFix>> WelcomeScreenAsync()
    {
        if (values.WelcomeScreen is null && values.WelcomeDescription is null && values.WelcomeChannels is null)
        {
            return [];
        }

        // Discord does not say in the welcome screen whether it is on; a feature of the server does.
        var server = await discord.ObjectAsync($"/guilds/{guild}");
        var now = await discord.FindAsync($"/guilds/{guild}/welcome-screen") ?? [];
        List<LiveFix> found = [];
        JsonObject body = [];
        var isOn = (server["features"] as JsonArray)?.Any(feature => (string?)feature == "WELCOME_SCREEN_ENABLED") == true;
        if (values.WelcomeScreen is { } on && isOn != on.Value)
        {
            body["enabled"] = on.Value;
        }

        if (values.WelcomeDescription is { } description && (string?)now["description"] != description.Value)
        {
            body["description"] = description.Value;
        }

        if (values.WelcomeChannels is { } channels)
        {
            var wanted = await WelcomeChannelsAsync(channels.Value, found);
            if (wanted is not null && !SameChannels(wanted, now["welcome_channels"] as JsonArray))
            {
                body["welcome_channels"] = wanted;
            }
        }

        if (body.Count > 0)
        {
            found.Add(new("the welcome screen", () => discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}/welcome-screen", (JsonObject)body.DeepClone())));
        }

        return found;
    }

    /// <summary>The wanted welcome screen channels as Discord takes them.</summary>
    /// <param name="channels">The channels by name.</param>
    /// <param name="found">Where a name that cannot be looked up goes.</param>
    /// <returns>The list, or null when one of the names cannot be looked up.</returns>
    private async Task<JsonArray?> WelcomeChannelsAsync(IReadOnlyList<WantedWelcomeChannel> channels, List<LiveFix> found)
    {
        var all = await discord.ListAsync($"/guilds/{guild}/channels");
        var emojis = channels.Any(channel => channel.Emoji is [':', .., ':'])
            ? await discord.ListAsync($"/guilds/{guild}/emojis")
            : [];
        JsonArray list = [];
        foreach (var channel in channels)
        {
            var own = channel.Emoji is [':', .. var name, ':'] ? name : null;
            var emoji = own is null ? null : (string?)emojis.FirstOrDefault(each => (string?)each["name"] == own)?["id"];
            if (Find(all, channel.Channel, []) is not { } id || (own is not null && emoji is null))
            {
                found.Add(new($"a setting of {LiveRestoreValues.Prefix}WELCOME_CHANNELS, which names a channel or emoji that is not there, or more than one channel"));
                return null;
            }

            list.Add((JsonNode)new JsonObject
            {
                ["channel_id"] = id,
                ["description"] = channel.Description,
                ["emoji_id"] = emoji,
                ["emoji_name"] = own ?? channel.Emoji,
            });
        }

        return list;
    }

    /// <summary>Whether the welcome screen shows the wanted channels in their order.</summary>
    /// <param name="wanted">What is wanted.</param>
    /// <param name="now">What Discord has.</param>
    /// <returns>True when they match.</returns>
    private static bool SameChannels(JsonArray wanted, JsonArray? now)
        => wanted.Count == (now?.Count ?? 0) && wanted.Zip(now ?? []).All(pair =>
            ((string[])["channel_id", "description", "emoji_id", "emoji_name"]).All(field => (string?)pair.First?[field] == (string?)pair.Second?[field]));

    /// <summary>Onboarding: whether it is on, its mode and its default channels.</summary>
    /// <returns>One change with what differs.</returns>
    private async Task<IReadOnlyList<LiveFix>> OnboardingAsync()
    {
        if (values.Onboarding is null && values.OnboardingMode is null && values.OnboardingChannels is null)
        {
            return [];
        }

        var now = await discord.ObjectAsync($"/guilds/{guild}/onboarding");
        List<LiveFix> found = [];
        JsonObject body = [];
        if (values.Onboarding is { } on && ((bool?)now["enabled"] ?? false) != on.Value)
        {
            body["enabled"] = on.Value;
        }

        if (values.OnboardingMode is { } mode && ((int?)now["mode"] ?? 0) != mode.Value)
        {
            body["mode"] = mode.Value;
        }

        if (values.OnboardingChannels is { } channels)
        {
            var all = await discord.ListAsync($"/guilds/{guild}/channels");
            var ids = channels.Value.Select(name => Find(all, name, [])).ToList();
            var held = (now["default_channel_ids"] as JsonArray ?? []).Select(id => (string?)id).ToHashSet(StringComparer.Ordinal);
            if (ids.Contains(null))
            {
                found.Add(Unnamed(LiveRestoreValues.Prefix + "ONBOARDING_CHANNELS"));
            }
            else if (!held.SetEquals(ids))
            {
                body["default_channel_ids"] = new JsonArray([.. ids.Select(id => JsonValue.Create(id))]);
            }
        }

        if (body.Count > 0)
        {
            found.Add(new("onboarding", () => discord.SendAsync(HttpMethod.Put, $"/guilds/{guild}/onboarding", (JsonObject)body.DeepClone())));
        }

        return found;
    }

    /// <summary>Running pauses of invites and direct messages. Both go in one request, as the route replaces them together.</summary>
    /// <returns>The change, when one is running.</returns>
    private async Task<IReadOnlyList<LiveFix>> PausesAsync()
    {
        if (!values.LiftPauses)
        {
            return [];
        }

        var incidents = (await discord.ObjectAsync($"/guilds/{guild}"))["incidents_data"] as JsonObject;
        if (!IsAhead((string?)incidents?["invites_disabled_until"]) && !IsAhead((string?)incidents?["dms_disabled_until"]))
        {
            return [];
        }

        return [new("the pause of invites or direct messages", () => discord.SendAsync(
            HttpMethod.Put, $"/guilds/{guild}/incident-actions", new JsonObject { ["invites_disabled_until"] = null, ["dms_disabled_until"] = null }))];
    }
}
