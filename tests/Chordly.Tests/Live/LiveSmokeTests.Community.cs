using System.Globalization;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <content>Emojis, stickers and sounds, scheduled events, the bot's own profile, and invites.</content>
public partial class LiveSmokeTests
{
    private const string CommunityPrefix = Prefix + "-community";

    /// <summary>An invite of Discord's own public server for developers, which the test bot is not in.</summary>
    private const string AnotherServersInvite = "discord-developers";

    private static async Task CoverCommunityAsync(LiveRun run, string bot)
    {
        using var rest = run.Bot.CreateClient();
        var guild = ulong.Parse(Environment.GetEnvironmentVariable("CHORDLY_LIVE_GUILD_ID")!, CultureInfo.InvariantCulture);

        var reason = NewReasons();

        var category = IdIn(await run.CallAsync("save_channel", "a category for events and invites", ("name", CommunityPrefix), ("type", "category")));
        var voice = IdIn(await run.CallAsync("save_channel", "a voice channel for events", ("name", CommunityPrefix + "-voice"), ("type", "voice"), ("categoryId", category)));
        var other = IdIn(await run.CallAsync("save_channel", "another voice channel for events", ("name", CommunityPrefix + "-voice-2"), ("type", "voice"), ("categoryId", category)));
        var stage = IdIn(await run.CallAsync("save_channel", "a stage for events", ("name", CommunityPrefix + "-stage"), ("type", "stage"), ("categoryId", category)));
        var role = IdIn(await run.CallAsync("save_role", "a role for emoji and invites", ("name", CommunityPrefix + "-role")));

        await StandardExpressionsAsync(run);
        await EmojiFormatsAsync(run, rest, role, bot, reason);
        await StickerFormatsAsync(run, bot, reason);

        var start = EventStart(DateTimeOffset.UtcNow);
        await OutsideEventAsync(run, rest, guild, start, bot, reason);
        if (voice is not null && other is not null)
        {
            await VoiceEventAsync(run, rest, guild, start, voice, other);
        }

        if (stage is not null)
        {
            await StageEventAsync(run, rest, guild, start, stage);
        }

        await RepeatingEventsAsync(run, rest, guild, start, bot, reason);

        if (voice is not null)
        {
            await InviteOptionsAsync(run, rest, voice, start, bot, reason);
            await RestrictedInviteAsync(run, rest, guild, voice, role, bot);
        }

        await AnotherServersInviteAsync(run, bot);

        if (role is not null)
        {
            await run.RemoveAsync("delete_role", "the role for emoji and invites", ("roleId", role));
        }

        foreach (var channel in (string?[])[voice, other, stage, category])
        {
            if (channel is not null)
            {
                await run.RemoveAsync("delete_channel", "a channel for events and invites", ("channelId", channel));
            }
        }
    }

    /// <summary>Makes reasons no earlier run gave, as the audit log keeps theirs. They are not ASCII, as they travel in a header.</summary>
    /// <returns>What gives the reason for a change.</returns>
    private static Func<string, string> NewReasons()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        return what => $"chordly-live {tag} {what}: déjà vu ✓ 音";
    }

    private static async Task CoverIdentityAsync(LiveRun run, string bot)
    {
        using var rest = run.Bot.CreateClient();
        await IdentityAsync(run, rest, ulong.Parse(run.GuardedServerId, CultureInfo.InvariantCulture), bot, NewReasons());
    }

    /// <summary>Asks Discord directly for what no tool shows. A failure is kept as one line, so that the run goes on.</summary>
    private static async Task<T?> AskCommunityAsync<T>(LiveRun run, string tool, string step, Func<Task<T>> ask)
        where T : class
    {
        try
        {
            return await ask();
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            run.Fail(tool, step + " (asked of Discord directly)", e.Message);
            return null;
        }
    }

    /// <summary>Looks for the reasons of some calls in the audit log, among what the bot itself did.</summary>
    /// <param name="run">The run.</param>
    /// <param name="bot">The bot's ID.</param>
    /// <param name="action">The kind of entry: its name, or its number where the client library has no name for it.</param>
    /// <param name="what">What the entries are, for the report.</param>
    /// <param name="reasons">The reasons.</param>
    private static Task ReasonsArriveAsync(LiveRun run, string bot, string action, string what, params string[] reasons)
        => run.ExpectSoonAsync("get_audit_log", "the reason of " + what, [.. reasons.Select(reason => "| reason: " + reason)], ("userId", bot), ("actionType", action), ("limit", 100));

    // ---- emojis, stickers and sounds ----

    /// <summary>What Discord itself offers: the lists, and one of each by its ID.</summary>
    private static async Task StandardExpressionsAsync(LiveRun run)
    {
        var sounds = await run.CallAsync("get_expressions", "standard sounds", ("kind", "sound"), ("scope", "standard"));
        if (FirstSound().Match(sounds ?? string.Empty) is { Success: true } sound)
        {
            await run.ExpectAsync("get_expressions", "one standard sound", [sound.Value], ("kind", "sound"), ("scope", "standard"), ("id", sound.Groups[1].Value));

            // Discord keeps each sound's file at a fixed address, as an MP3 or an OGG.
            var copy = IdIn(await run.CallAsync(
                "save_expression", "new sound from an address", ("kind", "sound"), ("name", "chordly_live_copy"), ("imageUrl", "https://cdn.discordapp.com/soundboard-sounds/" + sound.Groups[1].Value)));
            if (copy is not null)
            {
                await run.ExpectAsync("get_expressions", "the sound from an address", ["chordly_live_copy (ID: " + copy], ("kind", "sound"), ("id", copy));
                await run.RemoveAsync("delete_expression", "the sound from an address", ("kind", "sound"), ("id", copy));
            }
        }
        else
        {
            run.Fail("get_expressions", "one standard sound", "The list of standard sounds names none.");
        }

        var packs = await run.CallAsync("get_expressions", "standard sticker packs", ("kind", "sticker"), ("scope", "standard"));
        if (FirstPackSticker().Match(packs ?? string.Empty) is { Success: true } sticker)
        {
            await run.ExpectAsync(
                "get_expressions", "one standard sticker", [$"Sticker: **{sticker.Groups[1].Value}** (ID: {sticker.Groups[2].Value})", "\nFormat: "],
                ("kind", "sticker"), ("scope", "standard"), ("id", sticker.Groups[2].Value));
        }
        else
        {
            run.Fail("get_expressions", "one standard sticker", "The list of standard sticker packs names no sticker.");
        }
    }

    /// <summary>Emoji of the application and of the server in each format and from each kind of source, and then the sounds, one of which shows an emoji.</summary>
    private static async Task EmojiFormatsAsync(LiveRun run, RestClient rest, string? role, string bot, Func<string, string> reason)
    {
        var me = await AskCommunityAsync(run, "save_expression", "the bot's own picture", () => rest.GetCurrentUserAsync(cancellationToken: LiveStop.Token));
        var png = LiveFiles.Png(64);
        (string Label, string Argument, string? Value)[] sources =
        [
            ("from an address", "imageUrl", me?.AvatarHash is { } hash ? $"https://cdn.discordapp.com/avatars/{me.Id}/{hash}.png?size=64" : null),
            ("from base64 alone", "image", png[(png.IndexOf(',', StringComparison.Ordinal) + 1)..]),
        ];
        foreach (var (label, argument, value) in sources)
        {
            if (value is null)
            {
                run.Fail("save_expression", "application emoji " + label, "The test bot has no picture whose address could be used.");
                continue;
            }

            if (IdIn(await run.CallAsync("save_expression", "application emoji " + label, ("scope", "application"), ("name", "chordly_live_app"), (argument, value))) is not { } made)
            {
                continue;
            }

            await run.ExpectAsync("get_expressions", "application emoji " + label, [$"Emoji: **chordly_live_app** (ID: {made})", "Animated: False"], ("scope", "application"), ("id", made));
            await run.RemoveAsync("delete_expression", "application emoji " + label, ("scope", "application"), ("id", made));
        }

        if (IdIn(await run.CallAsync("save_expression", "animated GIF emoji", ("name", "chordly_live_gif"), ("image", LiveFiles.AnimatedGif(64)))) is { } moving)
        {
            await run.ExpectAsync("get_expressions", "the animated emoji", ["Animated: True", $"<a:chordly_live_gif:{moving}>"], ("id", moving));
            await run.RemoveAsync("delete_expression", "the animated emoji", ("id", moving));
        }

        var emojiReason = reason("emoji");
        var emoji = IdIn(await run.CallAsync("save_expression", "JPEG emoji for one role", ("name", "chordly_live_jpeg"), ("image", LiveFiles.Jpeg(64)), ("roles", role), ("reason", emojiReason)));
        if (emoji is not null)
        {
            await run.ExpectAsync("get_expressions", "the emoji for one role", ["Emoji: **chordly_live_jpeg**", "Usable by roles: " + (role ?? "everyone")], ("id", emoji));
            await run.CallAsync("save_expression", "rename the emoji and let everyone use it", ("id", emoji), ("name", "chordly_live_all"), ("roles", string.Empty));
            await run.ExpectAsync("get_expressions", "the emoji for everyone", ["Emoji: **chordly_live_all**", "Usable by roles: everyone"], ("id", emoji));
            await ReasonsArriveAsync(run, bot, "EmojiCreate", "a new emoji", emojiReason);
        }

        await SoundOptionsAsync(run, emoji, bot, reason);
        if (emoji is not null)
        {
            await run.RemoveAsync("delete_expression", "the JPEG emoji", ("id", emoji));
        }
    }

    private static async Task SoundOptionsAsync(LiveRun run, string? emoji, string bot, Func<string, string> reason)
    {
        string created = reason("new sound"), edited = reason("edited sound"), deleted = reason("deleted sound");
        var sound = IdIn(await run.CallAsync(
            "save_expression", "OGG sound with volume and emoji", ("kind", "sound"), ("name", "chordly_live_ogg"), ("image", LiveFiles.Ogg()), ("volume", 0.5), ("emoji", "🎵"), ("reason", created)));
        if (sound is null)
        {
            return;
        }

        await run.ExpectAsync("get_expressions", "the OGG sound", [$"- chordly_live_ogg (ID: {sound}) | volume 0.5 | emoji 🎵"], ("kind", "sound"), ("id", sound));
        await run.CallAsync("save_expression", "rename the sound and turn it down", ("kind", "sound"), ("id", sound), ("name", "chordly_live_quiet"), ("volume", 0.25), ("reason", edited));
        await run.ExpectAsync("get_expressions", "the quieter sound", [$"- chordly_live_quiet (ID: {sound}) | volume 0.25 | emoji 🎵"], ("kind", "sound"), ("id", sound));
        if (emoji is not null)
        {
            await run.CallAsync("save_expression", "a custom emoji for the sound", ("kind", "sound"), ("id", sound), ("emoji", emoji));
            await run.ExpectAsync("get_expressions", "the sound with a custom emoji", ["| emoji " + emoji], ("kind", "sound"), ("id", sound));
        }

        await run.CallAsync("save_expression", "no emoji for the sound", ("kind", "sound"), ("id", sound), ("emoji", string.Empty));
        await run.LacksAsync("get_expressions", "the sound without an emoji", ["| emoji"], ("kind", "sound"), ("id", sound));
        await run.RemoveAsync("delete_expression", "the OGG sound", ("kind", "sound"), ("id", sound), ("reason", deleted));

        // The client library has no names for these three kinds of entry, so the tool is given Discord's numbers.
        await ReasonsArriveAsync(run, bot, "130", "a new sound", created);
        await ReasonsArriveAsync(run, bot, "131", "an edited sound", edited);
        await ReasonsArriveAsync(run, bot, "132", "a deleted sound", deleted);
    }

    private static async Task StickerFormatsAsync(LiveRun run, string bot, Func<string, string> reason)
    {
        var stickerReason = reason("sticker");
        foreach (var (name, image, format) in new[]
        {
            ("chordly_live_gif", LiveFiles.AnimatedGif(320), nameof(StickerFormat.Gif)),
            ("chordly_live_apng", LiveFiles.AnimatedPng(320), nameof(StickerFormat.APng)),
        })
        {
            var sticker = IdIn(await run.CallAsync(
                "save_expression", format + " sticker with a description", ("kind", "sticker"), ("name", name), ("image", image), ("description", "Two colours"), ("tags", "colour, test"), ("reason", stickerReason)));
            if (sticker is null)
            {
                continue;
            }

            await run.ExpectAsync(
                "get_expressions", $"the {format} sticker", [$"Sticker: **{name}** (ID: {sticker})", "Format: " + format, "Description: Two colours", "Tags: colour, test"], ("kind", "sticker"), ("id", sticker));
            await run.CallAsync(
                "save_expression", $"edit the {format} sticker", ("kind", "sticker"), ("id", sticker), ("name", name + "_2"), ("description", "Still two colours"), ("tags", "other"));
            await run.ExpectAsync("get_expressions", $"the edited {format} sticker", [$"Sticker: **{name}_2**", "Description: Still two colours", "Tags: other"], ("kind", "sticker"), ("id", sticker));
            await run.RemoveAsync("delete_expression", $"the {format} sticker", ("kind", "sticker"), ("id", sticker));
        }

        await ReasonsArriveAsync(run, bot, "StickerCreate", "a new sticker", stickerReason);
    }

    // ---- scheduled events ----

    /// <summary>
    /// When the events start: a Wednesday evening at least two days from now, and early enough in its month that "monthly" is one of
    /// the first four Wednesdays and "yearly" a day every year has.
    /// </summary>
    /// <param name="now">The time now.</param>
    /// <returns>The start, on the hour, in UTC.</returns>
    internal static DateTimeOffset EventStart(DateTimeOffset now)
    {
        var start = new DateTimeOffset(now.UtcDateTime.Date.AddDays(2).AddHours(18), TimeSpan.Zero);
        while (start.DayOfWeek != DayOfWeek.Wednesday || start.Day > 28)
        {
            start = start.AddDays(1);
        }

        return start;
    }

    /// <summary>The words the save_event tool takes to make an event repeat, with what a read shows for one that starts at a time.</summary>
    /// <param name="start">The start, on one of the first 28 days of a month.</param>
    /// <returns>Each word and its text.</returns>
    internal static (string Word, string Shown)[] RepeatTexts(DateTimeOffset start)
    {
        var month = start.ToString("MMMM", CultureInfo.InvariantCulture);
        string[] ordinals = ["first", "second", "third", "fourth"];
        return
        [
            ("daily", "daily"),
            ("weekdays", "daily on weekdays"),
            ("weekly", $"weekly on {start.DayOfWeek}"),
            ("every_other_week", $"every other week on {start.DayOfWeek}"),
            ("monthly", $"monthly on the {ordinals[(start.Day - 1) / 7]} {start.DayOfWeek}"),
            ("yearly", $"yearly in {month} on day {start.Day}"),
        ];
    }

    /// <summary>How many people an answer of get_events lists as interested, or null when it is no such list.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>The number, or null.</returns>
    internal static int? InterestedIn(string answer)
        => answer.StartsWith("No users are interested in this ", StringComparison.Ordinal) ? 0
            : InterestedList().Match(answer) is { Success: true } list ? int.Parse(list.Groups[1].Value, CultureInfo.InvariantCulture)
            : null;

    private static string EventTime(DateTimeOffset time) => time.ToString("o", CultureInfo.InvariantCulture);

    /// <summary>A time as a list of events shows it.</summary>
    private static string StartsAt(DateTimeOffset time) => string.Create(CultureInfo.InvariantCulture, $"Starts: {time:u}");

    private static ulong CommunityId(string id) => ulong.Parse(id, CultureInfo.InvariantCulture);

    private static Task<GuildScheduledEvent?> EventAsync(LiveRun run, RestClient rest, ulong guild, string id, string step)
        => AskCommunityAsync(run, "save_event", step, () => rest.GetGuildScheduledEventAsync(guild, CommunityId(id), cancellationToken: LiveStop.Token));

    /// <summary>An event outside Discord: every field, its picture, who is interested, and its way from scheduled to completed.</summary>
    private static async Task OutsideEventAsync(LiveRun run, RestClient rest, ulong guild, DateTimeOffset start, string bot, Func<string, string> reason)
    {
        const string Name = CommunityPrefix + "-outside", Renamed = CommunityPrefix + "-outside-moved";
        string created = reason("new event"), edited = reason("edited event");
        var id = IdIn(await run.CallAsync(
            "save_event", "outside Discord, with a picture", ("name", Name), ("entityType", "external"), ("location", "Somewhere"), ("description", "Made by the live test"),
            ("scheduledStartTime", EventTime(start)), ("scheduledEndTime", EventTime(start.AddHours(1))), ("image", LiveFiles.Png(320)), ("reason", created)));
        if (id is null)
        {
            return;
        }

        await run.ExpectAsync("get_events", "the event outside Discord", [$"{Name} (ID: {id}) | External | Scheduled | {StartsAt(start)} | Location: Somewhere"], ("eventId", id));
        if (await EventAsync(run, rest, guild, id, "the event's picture, description and end") is { } first)
        {
            run.Check("save_event", "the picture of a new event", first.HasCoverImage, "The event has no picture.");
            run.Check("save_event", "the description and end of a new event", first.Description == "Made by the live test" && first.ScheduledEndTime == start.AddHours(1), "They are not what was sent.");
        }

        var moved = start.AddDays(1);
        await run.CallAsync(
            "save_event", "a new name, time and place, and no picture", ("eventId", id), ("name", Renamed), ("scheduledStartTime", EventTime(moved)), ("scheduledEndTime", EventTime(moved.AddHours(2))),
            ("location", "Elsewhere"), ("reason", edited));
        await run.ExpectAsync("get_events", "the moved event", [$"{Renamed} (ID: {id}) | External | Scheduled | {StartsAt(moved)} | Location: Elsewhere"], ("eventId", id));
        if (await EventAsync(run, rest, guild, id, "the moved event's end") is { } second)
        {
            run.Check("save_event", "the new end of an event", second.ScheduledEndTime == moved.AddHours(2), "It is not what was sent.");
        }

        await run.CallAsync("save_event", "remove the picture", ("eventId", id), ("image", string.Empty));
        if (await EventAsync(run, rest, guild, id, "the event without a picture") is { } without)
        {
            run.Check("save_event", "the picture is gone", !without.HasCoverImage, "The event still has a picture.");
        }

        await run.CallAsync("save_event", "a picture for an event that has none", ("eventId", id), ("image", LiveFiles.Png(320)));
        if (await EventAsync(run, rest, guild, id, "the event with a new picture") is { } with)
        {
            run.Check("save_event", "the picture is set", with.HasCoverImage, "The event has no picture.");
        }

        await InterestAsync(run, id);

        await run.RefusalAsync("save_event", "complete an event that has not started", "an event must be active before it is completed.", ["Discord API error 400"], ("eventId", id), ("status", "completed"));
        await run.CallAsync("save_event", "start the event", ("eventId", id), ("status", "active"));
        await run.ExpectAsync("get_events", "the active event", [$"(ID: {id}) | External | Active |"], ("eventId", id));
        await run.RefusalAsync("save_event", "schedule an event that has started", "an active event can only be completed.", ["Discord API error 400"], ("eventId", id), ("status", "scheduled"));
        await run.ExpectAsync("save_event", "complete the event", ["status Completed"], ("eventId", id), ("status", "completed"));
        await run.RefusalAsync("save_event", "start an event that is over", "a completed event cannot change any more.", ["Discord API error 400", "non-scheduled"], ("eventId", id), ("status", "active"));
        await run.LacksAsync("get_events", "a completed event is not listed", [id]);

        await ReasonsArriveAsync(run, bot, "GuildScheduledEventCreate", "a new event", created);
        await ReasonsArriveAsync(run, bot, "GuildScheduledEventUpdate", "an edited event", edited);
    }

    /// <summary>Who is interested in an event. Whether its maker counts is up to Discord, so the number is held against the list.</summary>
    private static async Task InterestAsync(LiveRun run, string id)
    {
        await run.LacksAsync("get_events", "without how many are interested", ["Interested:"], ("eventId", id), ("withUserCount", false));
        var count = IdIn(await run.CallAsync("get_events", "with how many are interested", ("eventId", id), ("withUserCount", true)), InterestedCount());
        var listed = InterestedIn(await run.QuietAsync("get_events", ("eventId", id), ("users", true)));
        run.Check("get_events", "the list of who is interested is as long as the number", count is not null && listed?.ToString(CultureInfo.InvariantCulture) == count, $"The event says {count ?? "nothing"} and the list has {listed?.ToString(CultureInfo.InvariantCulture) ?? "no number"}.");
        var limited = InterestedIn(await run.QuietAsync("get_events", ("eventId", id), ("users", true), ("limit", 1)));
        run.Check("get_events", "at most one of who is interested", limited is 0 or 1, "The answer is not a list of at most one.");
    }

    private static async Task VoiceEventAsync(LiveRun run, RestClient rest, ulong guild, DateTimeOffset start, string voice, string other)
    {
        var id = IdIn(await run.CallAsync("save_event", "in a voice channel", ("name", CommunityPrefix + "-in-voice"), ("entityType", "voice"), ("channelId", voice), ("scheduledStartTime", EventTime(start))));
        if (id is null)
        {
            return;
        }

        await run.ExpectAsync("get_events", "the event in a voice channel", [$"(ID: {id}) | Voice | Scheduled | {StartsAt(start)}"], ("eventId", id));
        if (await EventAsync(run, rest, guild, id, "the event's voice channel") is { } first)
        {
            run.Check("save_event", "the voice channel of a new event", first.ChannelId == CommunityId(voice), "It is not the one that was sent.");
        }

        await run.CallAsync("save_event", "to another voice channel", ("eventId", id), ("channelId", other));
        if (await EventAsync(run, rest, guild, id, "the event's new voice channel") is { } second)
        {
            run.Check("save_event", "the new voice channel of an event", second.ChannelId == CommunityId(other), "It is not the one that was sent.");
        }

        await run.ExpectAsync("save_event", "cancel the event", ["status Canceled"], ("eventId", id), ("status", "canceled"));
        await run.LacksAsync("get_events", "a canceled event is not listed", [id]);
    }

    private static async Task StageEventAsync(LiveRun run, RestClient rest, ulong guild, DateTimeOffset start, string stage)
    {
        var id = IdIn(await run.CallAsync("save_event", "on a stage", ("name", CommunityPrefix + "-on-stage"), ("entityType", "stage"), ("channelId", stage), ("scheduledStartTime", EventTime(start))));
        if (id is null)
        {
            return;
        }

        await run.ExpectAsync("get_events", "the event on a stage", [$"(ID: {id}) | StageInstance | Scheduled | {StartsAt(start)}"], ("eventId", id));
        if (await EventAsync(run, rest, guild, id, "the event's stage") is { } made)
        {
            run.Check("save_event", "the stage of a new event", made.ChannelId == CommunityId(stage), "It is not the one that was sent.");
        }

        await run.RemoveAsync("delete_event", "the event on a stage", ("eventId", id));
        await run.RefusalAsync("get_events", "a deleted event", "the event was just deleted.", ["Discord error 10070"], ("eventId", id));
    }

    /// <summary>An event for each way to repeat, which Discord is sent by hand. One loses its rule and picture, and one has an occurrence changed.</summary>
    private static async Task RepeatingEventsAsync(LiveRun run, RestClient rest, ulong guild, DateTimeOffset start, string bot, Func<string, string> reason)
    {
        string created = reason("new repeating event"), edited = reason("edited repeating event");
        foreach (var (word, shown) in RepeatTexts(start))
        {
            var id = IdIn(await run.CallAsync(
                "save_event", "new, repeats " + word, ("name", CommunityPrefix + "-repeats"), ("entityType", "external"), ("location", "Somewhere"), ("scheduledStartTime", EventTime(start)),
                ("scheduledEndTime", EventTime(start.AddHours(1))), ("repeats", word), ("image", word == "yearly" ? LiveFiles.Png(320) : null), ("reason", word == "daily" ? created : null)));
            if (id is null)
            {
                continue;
            }

            // The end of the line, or the count that follows it, shows that the rule says no more than this.
            await run.ExpectAsync("get_events", "repeats " + word, [$"{StartsAt(start)} | Location: Somewhere | Repeats: {shown} | Interested: "], ("eventId", id));
            if (word == "weekly")
            {
                await OccurrencesAsync(run, id, start.AddDays(7));
            }
            else if (word == "yearly")
            {
                await StopRepeatingAsync(run, rest, guild, id, edited);
            }

            await run.RemoveAsync("delete_event", "repeats " + word, ("eventId", id));
        }

        await ReasonsArriveAsync(run, bot, "GuildScheduledEventCreate", "a new repeating event", created);
        await ReasonsArriveAsync(run, bot, "GuildScheduledEventUpdate", "an edited repeating event", edited);
    }

    private static async Task StopRepeatingAsync(LiveRun run, RestClient rest, ulong guild, string id, string reason)
    {
        if (await EventAsync(run, rest, guild, id, "the repeating event's picture") is { } before)
        {
            run.Check("save_event", "the picture of a new repeating event", before.HasCoverImage, "The event has no picture.");
        }

        await run.CallAsync("save_event", "repeats none, without a picture", ("eventId", id), ("repeats", "none"), ("image", string.Empty), ("reason", reason));
        await run.LacksAsync("get_events", "an event that no longer repeats", ["Repeats:"], ("eventId", id));
        if (await EventAsync(run, rest, guild, id, "the event that no longer repeats") is { } after)
        {
            run.Check("save_event", "the picture went with the repeating", !after.HasCoverImage, "The event still has a picture.");
        }
    }

    /// <summary>One occurrence of a weekly event of an hour: moved, ended later, put back and canceled, and the change undone.</summary>
    private static async Task OccurrencesAsync(LiveRun run, string id, DateTimeOffset second)
    {
        static string At(DateTimeOffset time) => time.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

        var made = await run.CallAsync(
            "save_event_exception", "move the second", ("eventId", id), ("originalStartTime", EventTime(second)), ("scheduledStartTime", EventTime(second.AddHours(1))), ("scheduledEndTime", EventTime(second.AddHours(3))));
        if (IdIn(made, ExceptionId()) is not { } exception)
        {
            return;
        }

        run.Check(
            "save_event_exception", "the second is moved", LiveRun.Missing(made!, ["starts " + At(second.AddHours(1)), "ends " + At(second.AddHours(3)), "canceled: false"]) is null, "The answer has other times: " + made);
        await run.ExpectAsync(
            "save_event_exception", "a later end for the second", ["starts " + At(second.AddHours(1)), "ends " + At(second.AddHours(4))], ("eventId", id), ("exceptionId", exception), ("scheduledEndTime", EventTime(second.AddHours(4))));
        await run.ExpectAsync(
            "save_event_exception", "cancel the second at its own time", ["starts as scheduled, ends as scheduled, canceled: true"],
            ("eventId", id), ("exceptionId", exception), ("scheduledStartTime", string.Empty), ("scheduledEndTime", string.Empty), ("canceled", true));

        var counts = await run.CallAsync("get_events", "how many are interested in the second", ("eventId", id), ("exceptionIds", exception));
        var listed = InterestedIn(await run.QuietAsync("get_events", ("eventId", id), ("users", true), ("exceptionId", exception)));
        run.Check(
            "get_events", "the whole event has a number", WholeEventCount().IsMatch(counts ?? string.Empty), "The answer has no number for it.");
        run.Check(
            "get_events", "who is interested in the second", listed is not null && counts?.Contains($"Interested in changed occurrence {exception}: {listed}", StringComparison.Ordinal) == true, "The list is not as long as the number.");

        await run.RemoveAsync("delete_event_exception", "undo the change to the second", ("eventId", id), ("exceptionId", exception));
        await run.RefusalAsync("delete_event_exception", "undo it again", "the change was just undone.", ["Discord API error 404"], ("eventId", id), ("exceptionId", exception));
    }

    // ---- invites ----

    /// <summary>An invite with no end that gives temporary membership: its options, each way to look it up, and its end.</summary>
    private static async Task InviteOptionsAsync(LiveRun run, RestClient rest, string voice, DateTimeOffset start, string bot, Func<string, string> reason)
    {
        string created = reason("new invite"), deleted = reason("deleted invite");
        var made = await run.CallAsync("create_invite", "for ever, temporary membership", ("channelId", voice), ("maxAge", 0), ("temporary", true), ("unique", true), ("reason", created));
        if (IdIn(made, InviteCode()) is not { } code)
        {
            return;
        }

        run.Check("create_invite", "the answer says what was made", LiveRun.Missing(made!, ["Max Age: Never expires", "Max Uses: Unlimited", "Temporary membership: True"]) is null, "It does not name each option.");
        if (await AskCommunityAsync(run, "create_invite", "the invite's options", () => rest.GetGuildChannelInvitesAsync(CommunityId(voice), cancellationToken: LiveStop.Token)) is { } invites)
        {
            run.Check("create_invite", "the invite is for ever and temporary", invites.Any(invite => invite.Code == code && invite is { Temporary: true, MaxAge: 0, MaxUses: 0 }), "Discord has other options for it.");
        }

        var link = "https://discord.gg/" + code;
        await run.ExpectHiddenAsync(
            "get_invites", "of one channel",
            new([("the number of invites", "Retrieved 1 active invites:"), ("the link and channel", $"- {link} | Channel: {CommunityPrefix}-voice | "), ("its limits", "| Uses: 0 | Max Uses: Unlimited | Max Age: Never")]),
            ("channelId", voice));
        await run.ExpectHiddenAsync(
            "get_invites", "by its address", new([("the channel", $"Channel: {CommunityPrefix}-voice (ID: {voice})"), ("the member count", "Approximate members: "), ("the online count", "Approximate online: "), ("no end", "Expires: never")]),
            ("inviteCode", link));
        await run.ExpectHiddenAsync("get_invites", "without counts", new([("the code", code)], ("the member count", "Approximate members")), ("inviteCode", code), ("withCounts", false));

        var meeting = IdIn(await run.CallAsync(
            "save_event", "for the invite", ("name", CommunityPrefix + "-invited"), ("entityType", "voice"), ("channelId", voice), ("scheduledStartTime", EventTime(start))));
        if (meeting is not null)
        {
            await run.ExpectHiddenAsync(
                "get_invites", "with the event it points to",
                new([("the event", string.Create(CultureInfo.InvariantCulture, $"Event: {CommunityPrefix}-invited (ID: {meeting}) starts {start:u}"))]), ("inviteCode", code), ("eventId", meeting));
            await run.RemoveAsync("delete_event", "the event of the invite", ("eventId", meeting));
        }

        await run.RemoveAsync("delete_invite", "by its address", ("inviteCode", link), ("reason", deleted));
        await run.RefusalAsync("get_invites", "a deleted invite", "the invite was just deleted.", ["Discord API error 404"], ("inviteCode", code));
        await ReasonsArriveAsync(run, bot, "InviteCreate", "a new invite", created);
        await ReasonsArriveAsync(run, bot, "InviteDelete", "a deleted invite", deleted);
    }

    /// <summary>
    /// An invite for some people only that gives a role. The second person is the server's owner, the only other user there is; the
    /// invite is sent to nobody, and the report does not hold the owner's ID.
    /// </summary>
    private static async Task RestrictedInviteAsync(LiveRun run, RestClient rest, ulong guild, string voice, string? role, string bot)
    {
        var made = await run.CallAsync("create_invite", "for the bot, with a role", ("channelId", voice), ("maxAge", 600), ("targetUserIds", bot), ("roleIds", role), ("unique", true));
        if (IdIn(made, InviteCode()) is not { } code)
        {
            return;
        }

        run.Check("create_invite", "the answer says who it is for", LiveRun.Missing(made!, ["Only usable by: " + bot, .. role is null ? (string[])[] : ["Gives roles: " + role]]) is null, "It does not name the person and the role.");
        if (role is not null && await AskCommunityAsync(run, "create_invite", "the invite's role", () => rest.GetInviteAsync(code, cancellationToken: LiveStop.Token)) is { } invite)
        {
            run.Check("create_invite", "the invite gives the role", invite.Roles?.Any(given => given.Id == CommunityId(role)) == true, "Discord names no such role for it.");
        }

        var themself = ("the bot", bot);
        (string, object?)[] lookUp = [("inviteCode", code), ("withTargetUsers", true)];
        await run.ExpectHiddenAsync("get_invites", "who a new invite is for", new([("the bot alone", "\nOnly usable by: " + bot), ("the finished list", "\nLast change to the list: Completed (1 of 1 users)")]), lookUp);

        var owner = (await AskCommunityAsync(run, "edit_invite_targets", "the server's owner", () => rest.GetGuildAsync(guild, cancellationToken: LiveStop.Token)))?.OwnerId.ToString(CultureInfo.InvariantCulture);
        if (owner is not null && owner != bot)
        {
            var second = ("the second person", owner);
            await run.CallAsync("edit_invite_targets", "add one person", ("inviteCode", code), ("addUserIds", owner));
            await run.ExpectHiddenAsync("get_invites", "one person added", new([themself, second]), lookUp);
            await run.CallAsync("edit_invite_targets", "remove one person", ("inviteCode", code), ("removeUserIds", bot));
            await run.ExpectHiddenAsync("get_invites", "one person removed", new([second], themself), lookUp);
            await run.CallAsync("edit_invite_targets", "replace the list", ("inviteCode", "https://discord.gg/" + code), ("replaceUserIds", bot));
            await run.ExpectHiddenAsync("get_invites", "the list replaced", new([themself, ("the finished list", "Last change to the list: Completed")], second), lookUp);
            await run.CallAsync("edit_invite_targets", "add several people", ("inviteCode", code), ("addUserIds", bot + "," + owner));
            await run.ExpectHiddenAsync("get_invites", "several people added", new([themself, second]), lookUp);
            await run.CallAsync("edit_invite_targets", "remove several people", ("inviteCode", code), ("removeUserIds", bot + "," + owner));
            await run.ExpectHiddenAsync("get_invites", "several people removed", new([("that it is for everyone", "Only usable by: everyone (no restriction)")], themself, second), lookUp);
        }
        else
        {
            run.Fail("edit_invite_targets", "a second person", "The server's owner is not known, or is the bot itself.");
        }

        await run.RemoveAsync("delete_invite", "the invite for some people", ("inviteCode", code));
    }

    /// <summary>An invite of a server the run is not allowed is neither shown nor changed, though it is public.</summary>
    private static async Task AnotherServersInviteAsync(LiveRun run, string bot)
    {
        const string Why = "the invite belongs to a server that is not in CHORDLY_ALLOWED_GUILD_IDS.";
        const string Outside = "outside the servers in CHORDLY_ALLOWED_GUILD_IDS";
        await run.RefusalAsync("get_invites", "of another server", Why, [Outside], ("inviteCode", "https://discord.gg/" + AnotherServersInvite));
        await run.RefusalAsync("delete_invite", "of another server", Why, [Outside], ("inviteCode", "https://discord.gg/" + AnotherServersInvite));
        await run.RefusalAsync("edit_invite_targets", "of another server", Why, [Outside], ("inviteCode", AnotherServersInvite), ("addUserIds", bot));
    }

    // ---- the bot's own profile ----

    /// <summary>
    /// The bot's profile in the test server: applied by a process when it starts, changed and cleared with the tool, and remembered
    /// over a restart. Only what belongs to this one server is changed; the account's own name, picture and banner are not.
    /// Discord does not send a bio back, so of that only the answers are checked.
    /// </summary>
    private static async Task IdentityAsync(LiveRun run, RestClient rest, ulong guild, string bot, Func<string, string> reason)
    {
        const string Tool = "edit_bot_identity", Started = Prefix + "-started", Kept = Prefix + "-kept", Changed = Prefix + "-changed";
        var server = guild.ToString(CultureInfo.InvariantCulture);
        var user = CommunityId(bot);
        Task<GuildUser?> MemberAsync(string step) => AskCommunityAsync(run, Tool, step, () => rest.GetGuildUserAsync(guild, user, cancellationToken: LiveStop.Token));
        Task<CurrentUser?> AccountAsync() => AskCommunityAsync(run, Tool, "the bot's account", () => rest.GetCurrentUserAsync(cancellationToken: LiveStop.Token));
        Task ShowsAsync(string step, string nickname) => run.ExpectAsync("get_bot_identity", step, [$"Nickname in server {server}: {nickname}"]);
        static bool IsApplied(LiveIdentity process) => process.Said.Contains("Applied the configured bot identity", StringComparison.Ordinal);

        if (await MemberAsync("the profile before") is not { } before || await AccountAsync() is not { } account)
        {
            return; // without these the profile could not be put back
        }

        // The answer names the application's owner, so it is not shown.
        await run.ExpectHiddenAsync(
            "get_bot_identity", "with the server and the application",
            new([("the account", $"Account name: {account.Username}\nID: {bot}\n"), ("the one server", "\n\nServers (1):\n- "), ("the server's ID", $"(ID: {server})"), ("the application", "\n\nApplication: "), ("whether it is public", "\n - Public bot: ")]),
            ("include", "servers,application"));

        var folder = Directory.CreateTempSubdirectory("chordly-live-identity-").FullName;
        try
        {
            string avatar = Path.Combine(folder, "avatar.png"), banner = Path.Combine(folder, "banner.png");
            await File.WriteAllBytesAsync(avatar, PictureBytes(128), LiveStop.Token);
            await File.WriteAllBytesAsync(banner, PictureBytes(320), LiveStop.Token);

            string? startedAvatar = null, startedBanner = null;
            var first = await LiveIdentity.StartAsync(run.Bot, server, folder, new LiveProfile(Started, "Started by the live test", avatar, banner));
            try
            {
                await UntilAsync(() => Task.FromResult(IsApplied(first) || LiveRun.IsTooFast(first.Said)));
            }
            catch
            {
                await first.DisposeAsync(); // the run was cancelled
                throw;
            }

            var pictures = !LiveRun.IsTooFast(first.Said);
            if (!pictures)
            {
                // Discord refused all of the profile because of the pictures, so the rest is applied without them.
                run.Skip(Tool, "a profile with pictures at the start: " + LiveRun.TooFast);
                await first.DisposeAsync();
                first = await LiveIdentity.StartAsync(run.Bot, server, folder, new LiveProfile(Started, "Started by the live test"));
            }

            await using (first)
            {
                run.Check(Tool, "a profile is applied at the start", await UntilAsync(() => Task.FromResult(IsApplied(first))), first.Said);
                await ShowsAsync("the nickname from the start", Started);
                if (pictures && await MemberAsync("the pictures from the start") is { } member)
                {
                    (startedAvatar, startedBanner) = (member.GuildAvatarHash, member.GuildBannerHash);
                    run.Check(Tool, "the avatar and banner from the start", member is { HasGuildAvatar: true, HasGuildBanner: true }, "The bot does not have both in the server.");
                }

                var (isError, text) = await first.RenameAsync(Kept, "Kept by the live test");
                run.Check(Tool, "a nickname and bio to remember", !isError && text.Contains($"is now '{Kept}'", StringComparison.Ordinal) && !text.Contains("could not be saved", StringComparison.Ordinal), text);
            }

            var changedReason = reason("nickname");
            await run.ExpectAsync(Tool, "another nickname, by another process", [$"is now '{Changed}'."], ("nickname", Changed), ("reason", changedReason));
            await ReasonsArriveAsync(run, bot, "GuildUserUpdate", "a new nickname", changedReason);

            // The same folder and the first nickname again: what was chosen in the server comes before what is configured.
            await using (var second = await LiveIdentity.StartAsync(run.Bot, server, folder, new LiveProfile(Started, "Started by the live test")))
            {
                run.Check(Tool, "a profile is applied after a restart", await UntilAsync(() => Task.FromResult(IsApplied(second))), second.Said);
                await ShowsAsync("the nickname that was remembered", Kept);
            }

            var bio = $"The bot's bio in server {server} was updated.";
            if (!await run.ExpectUnlessTooFastAsync(
                Tool, "bio, avatar and banner", [bio, $"The bot's avatar in server {server} was updated.", $"The bot's banner in server {server} was updated."],
                ("bio", "Made by the live test"), ("avatar", LiveFiles.Png(160)), ("banner", LiveFiles.Png(300))))
            {
                run.Coverage.LeaveOut(Tool + ".avatar");
                run.Coverage.LeaveOut(Tool + ".banner");
                await run.ExpectAsync(Tool, "bio", [bio], ("bio", "Made by the live test"));
            }
            else if (await MemberAsync("the new pictures") is { } changed)
            {
                run.Check(Tool, "the new avatar and banner", changed is { HasGuildAvatar: true, HasGuildBanner: true } && changed.GuildAvatarHash != startedAvatar && changed.GuildBannerHash != startedBanner, "The bot still has the earlier ones, or none.");
            }

            await run.ExpectAsync(
                Tool, "clear bio, avatar and banner", [$"The bot's bio in server {server} was cleared.", $"The bot's avatar in server {server} was removed.", $"The bot's banner in server {server} was removed."],
                ("bio", string.Empty), ("avatar", string.Empty), ("banner", string.Empty));
            if (await MemberAsync("no pictures") is { } cleared)
            {
                run.Check(Tool, "the avatar and banner are gone", cleared is { HasGuildAvatar: false, HasGuildBanner: false }, "The bot still has one of its own in the server.");
            }

            await run.ExpectAsync(Tool, "reset the nickname", ["was reset; it now shows its account name."], ("nickname", string.Empty));
            await ShowsAsync("no nickname", "none (shows the account name)");
        }
        catch (Exception e) when (e is McpException or IOException or TimeoutException)
        {
            run.Fail(Tool, "start a process with a profile", e.Message);
        }
        finally
        {
            await PutProfileBackAsync(run, rest, guild, before.Nickname);
            Directory.Delete(folder, recursive: true);
        }

        if (await AccountAsync() is { } after)
        {
            run.Check(
                Tool, "the account itself is as it was", after.Username == account.Username && after.AvatarHash == account.AvatarHash && after.BannerHash == account.BannerHash, "The bot's own name, avatar or banner has changed.");
        }
    }

    private static byte[] PictureBytes(int size) => Convert.FromBase64String(LiveFiles.Png(size).Split(',')[1]);

    /// <summary>
    /// Gives the bot its nickname back and takes away what the run put on its profile, also when the run is giving up. The pictures
    /// are a request of their own, so that a refusal of one does not keep the nickname.
    /// </summary>
    private static async Task PutProfileBackAsync(LiveRun run, RestClient rest, ulong guild, string? nickname)
    {
        try
        {
            var member = await rest.ModifyCurrentGuildUserAsync(
                guild,
                options =>
                {
                    options.Nickname = nickname ?? string.Empty;
                    options.Bio = string.Empty;
                },
                cancellationToken: CancellationToken.None);
            if (member.HasGuildAvatar || member.HasGuildBanner)
            {
                await rest.ModifyCurrentGuildUserAsync(
                    guild,
                    options =>
                    {
                        options.Avatar = ImageProperties.Empty;
                        options.Banner = ImageProperties.Empty;
                    },
                    cancellationToken: CancellationToken.None);
            }
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            run.Fail("edit_bot_identity", "put the bot's profile back", e.Message);
        }
    }

    [GeneratedRegex(@"^- .+ \(ID: (\d+)\) \| volume ", RegexOptions.Multiline)]
    internal static partial Regex FirstSound();

    [GeneratedRegex(@"stickers\): (.+?) \(ID: (\d+)\)")]
    internal static partial Regex FirstPackSticker();

    [GeneratedRegex(@"\| Interested: (\d+)")]
    internal static partial Regex InterestedCount();

    [GeneratedRegex(@"^Retrieved (\d+) (?:interested users|users interested in this occurrence):")]
    private static partial Regex InterestedList();

    [GeneratedRegex(@"Interested in the whole event: \d+")]
    internal static partial Regex WholeEventCount();
}
