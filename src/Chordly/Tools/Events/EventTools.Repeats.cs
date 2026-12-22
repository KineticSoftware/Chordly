using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Events;

/// <summary>
/// The repeating half of <c>save_event</c>. NetCord's event properties have no recurrence field, so an event that repeats is created
/// and edited with raw requests. Discord only accepts a few patterns (the ones its own client offers), so the tool offers those
/// as words and works the details out from the start time instead of passing a free-form rule through.
/// </summary>
public sealed partial class EventTools
{
    /// <summary>The words <c>repeats</c> accepts.</summary>
    internal const string RepeatWords = "none, daily, weekdays, weekly, every_other_week, monthly or yearly";

    /// <summary>Reads a <c>repeats</c> word.</summary>
    /// <param name="repeats">The word given.</param>
    /// <returns>The word in its plain form.</returns>
    private static string RepeatChoice(string repeats) => ToolArguments.Choice(
        repeats, nameof(repeats),
        ("none", "none"),
        ("daily", "daily"),
        ("weekdays", "weekdays"),
        ("weekly", "weekly"),
        ("every_other_week", "every_other_week"),
        ("monthly", "monthly"),
        ("yearly", "yearly"));

    /// <summary>
    /// The rule Discord expects for one of the repeat words. The day of the week, the week of the month, the month and the day
    /// come from the start time in UTC, the same way the event's own times are given.
    /// </summary>
    /// <param name="word">The plain word from <see cref="RepeatChoice"/>, other than <c>none</c>.</param>
    /// <param name="start">When the first occurrence starts.</param>
    /// <returns>The <c>recurrence_rule</c> object.</returns>
    internal static JsonObject RepeatRule(string word, DateTimeOffset start)
    {
        var utc = start.UtcDateTime;
        var weekday = ((int)utc.DayOfWeek + 6) % 7;
        var rule = new JsonObject { ["start"] = utc.ToString(TimeFormat, CultureInfo.InvariantCulture), ["interval"] = 1 };
        switch (word)
        {
            case "daily":
                rule["frequency"] = (int)GuildScheduledEventRecurrenceRuleFrequency.Daily;
                break;
            case "weekdays":
                rule["frequency"] = (int)GuildScheduledEventRecurrenceRuleFrequency.Daily;
                rule["by_weekday"] = new JsonArray(0, 1, 2, 3, 4);
                break;
            case "weekly":
                rule["frequency"] = (int)GuildScheduledEventRecurrenceRuleFrequency.Weekly;
                rule["by_weekday"] = new JsonArray(weekday);
                break;
            case "every_other_week":
                rule["frequency"] = (int)GuildScheduledEventRecurrenceRuleFrequency.Weekly;
                rule["interval"] = 2;
                rule["by_weekday"] = new JsonArray(weekday);
                break;
            case "monthly":
                // The fifth is Discord's "last": a start on the 29th to 31st is the last of its weekday only when no later one fits.
                rule["frequency"] = (int)GuildScheduledEventRecurrenceRuleFrequency.Monthly;
                rule["by_n_weekday"] = new JsonArray(new JsonObject { ["n"] = (utc.Day - 1) / 7 + 1, ["day"] = weekday });
                break;
            case "yearly":
                rule["frequency"] = (int)GuildScheduledEventRecurrenceRuleFrequency.Yearly;
                rule["by_month"] = new JsonArray(utc.Month);
                rule["by_month_day"] = new JsonArray(utc.Day);
                break;
            default:
                throw new McpException($"repeats must be one of: {RepeatWords}.");
        }

        return rule;
    }

    /// <summary>Says how an event repeats, in words, or null when it does not.</summary>
    /// <param name="rule">The event's recurrence rule, or null.</param>
    /// <returns>For example <c>every other week on Monday</c>, or null.</returns>
    internal static string? DescribeRepeat(GuildScheduledEventRecurrenceRule? rule)
    {
        if (rule is null)
        {
            return null;
        }

        var text = new StringBuilder();
        var every = rule.Interval > 1;
        text.Append(rule.Frequency switch
        {
            GuildScheduledEventRecurrenceRuleFrequency.Daily => every ? $"every {rule.Interval.ToString(CultureInfo.InvariantCulture)} days" : "daily",
            GuildScheduledEventRecurrenceRuleFrequency.Weekly => every ? (rule.Interval == 2 ? "every other week" : $"every {rule.Interval.ToString(CultureInfo.InvariantCulture)} weeks") : "weekly",
            GuildScheduledEventRecurrenceRuleFrequency.Monthly => every ? $"every {rule.Interval.ToString(CultureInfo.InvariantCulture)} months" : "monthly",
            _ => every ? $"every {rule.Interval.ToString(CultureInfo.InvariantCulture)} years" : "yearly",
        });

        if (rule.ByWeekday is { Count: > 0 } days)
        {
            text.Append(days.Count == 5 && days.All(d => d <= GuildScheduledEventRecurrenceRuleWeekday.Friday) ? " on weekdays" : " on " + string.Join(", ", days));
        }

        if (rule.ByNWeekday is { Count: > 0 } nth)
        {
            text.Append(" on the ").Append(string.Join(", ", nth.Select(n => $"{(n.N == 5 ? "last" : Ordinal(n.N))} {n.Day}")));
        }

        if (rule.ByMonth is { Count: > 0 } months)
        {
            text.Append(" in ").Append(string.Join(", ", months));
        }

        if (rule.ByMonthDay is { Count: > 0 } monthDays)
        {
            text.Append(" on day ").Append(string.Join(", ", monthDays.Select(d => d.ToString(CultureInfo.InvariantCulture))));
        }

        return text.ToString();
    }

    /// <summary>1 becomes <c>first</c>, 2 <c>second</c>, and so on up to the fourth.</summary>
    /// <param name="n">The week number.</param>
    /// <returns>The word.</returns>
    private static string Ordinal(int n) => n switch { 1 => "first", 2 => "second", 3 => "third", 4 => "fourth", _ => n.ToString(CultureInfo.InvariantCulture) };

    /// <summary>Creates a repeating event with a raw request, from values <see cref="CreateAsync"/> has already checked.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="word">The plain repeat word, other than <c>none</c>.</param>
    /// <param name="properties">The checked event properties.</param>
    /// <param name="location">The location of an external event, or null.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> CreateRepeatingAsync(ulong guild, string word, GuildScheduledEventProperties properties, string? location, string? reason, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["name"] = properties.Name,
            ["privacy_level"] = (int)GuildScheduledEventPrivacyLevel.GuildOnly,
            ["scheduled_start_time"] = properties.ScheduledStartTime.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture),
            ["entity_type"] = (int)properties.EntityType,
        };
        if (properties.Description is not null)
        {
            body["description"] = properties.Description;
        }

        if (properties.ScheduledEndTime is { } end)
        {
            body["scheduled_end_time"] = end.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
        }

        if (properties.ChannelId is { } channel)
        {
            body["channel_id"] = channel.ToString(CultureInfo.InvariantCulture);
        }

        if (location is not null)
        {
            body["entity_metadata"] = new JsonObject { ["location"] = location.Trim() };
        }

        if (properties.Image is { } cover)
        {
            body["image"] = new Picture(true, cover).ToJson();
        }

        body["recurrence_rule"] = RepeatRule(word, properties.ScheduledStartTime);

        var answer = await DiscordErrors.RunAsync(async () =>
        {
            if (properties.ChannelId is { } target && properties.EntityType != GuildScheduledEventEntityType.External)
            {
                await RequireVoiceAsync(guild, target, cancellationToken);
            }

            return await RawRest.SendAsync(rest, HttpMethod.Post, $"/guilds/{guild}/scheduled-events", body, ToolArguments.Reason(reason), cancellationToken);
        }, nameof(SaveEvent));

        return $"Created scheduled event: {answer?["name"]} (ID: {answer?["id"]}) starting {answer?["scheduled_start_time"]}, repeating {RepeatName(word)}";
    }

    /// <summary>Changes an event with a raw request that also sets, or removes, its repeating.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="id">ID of the event.</param>
    /// <param name="word">The plain repeat word; <c>none</c> stops the event repeating.</param>
    /// <param name="fields">The other changes, already in Discord's field names.</param>
    /// <param name="start">The new start time, or null to keep the event's own.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> EditRepeatingAsync(ulong guild, ulong id, string word, JsonObject fields, DateTimeOffset? start, string? reason, CancellationToken cancellationToken)
    {
        var answer = await DiscordErrors.RunAsync(async () =>
        {
            if (word == "none")
            {
                fields["recurrence_rule"] = null;
            }
            else
            {
                var first = start ?? (await rest.GetGuildScheduledEventAsync(guild, id, cancellationToken: cancellationToken)).ScheduledStartTime;
                fields["recurrence_rule"] = RepeatRule(word, first);
            }

            return await RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/scheduled-events/{id}", fields, ToolArguments.Reason(reason), cancellationToken);
        }, nameof(SaveEvent));

        var status = answer?["status"] is { } s ? ((GuildScheduledEventStatus)s.GetValue<int>()).ToString() : "unknown";
        return $"Updated scheduled event: {answer?["name"]} (ID: {answer?["id"]}), status {status}, repeating {RepeatName(word)}";
    }

    /// <summary>The words for what an event does after a change.</summary>
    /// <param name="word">The plain repeat word.</param>
    /// <returns>For example <c>weekly</c>, or <c>no longer</c> for none.</returns>
    private static string RepeatName(string word) => word == "none" ? "stopped" : word.Replace('_', ' ');
}
