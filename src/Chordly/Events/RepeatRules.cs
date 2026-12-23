using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Events;

/// <summary>How events repeat: the words the tools take, the rule Discord takes, and the rule in words.</summary>
internal static class RepeatRules
{
    private const string Words = "none, daily, weekdays, weekly, every_other_week, monthly or yearly";

    /// <summary>Reads the <c>repeats</c> argument.</summary>
    /// <param name="repeats">The word given.</param>
    /// <returns>The word in its usual form.</returns>
    public static string Choice(string repeats) => ToolArguments.Choice(
        repeats, nameof(repeats),
        ("none", "none"),
        ("daily", "daily"),
        ("weekdays", "weekdays"),
        ("weekly", "weekly"),
        ("every_other_week", "every_other_week"),
        ("monthly", "monthly"),
        ("yearly", "yearly"));

    /// <summary>
    /// The recurrence rule for a repeat word, worked out from the start time in UTC. Discord allows only these shapes: daily (a set of
    /// weekdays), weekly or every other week on one weekday, monthly on the nth weekday, and yearly on a date.
    /// </summary>
    /// <param name="word">The repeat word; not "none".</param>
    /// <param name="start">When the first occurrence starts.</param>
    /// <returns>The rule.</returns>
    public static JsonObject Rule(string word, DateTimeOffset start)
    {
        var utc = start.UtcDateTime;
        var weekday = ((int)utc.DayOfWeek + 6) % 7; // Discord counts from Monday = 0.
        var rule = new JsonObject { ["start"] = EventTimes.Write(start), ["interval"] = 1 };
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
                throw new McpException($"repeats must be one of: {Words}.");
        }

        return rule;
    }

    /// <summary>A repeat word as the tools say it back.</summary>
    /// <param name="word">The repeat word.</param>
    /// <returns>The words; "stopped" for none.</returns>
    public static string Name(string word) => word == "none" ? "stopped" : word.Replace('_', ' ');

    /// <summary>Adds a recurrence rule in words.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="rule">The rule.</param>
    public static void Append(StringBuilder sb, GuildScheduledEventRecurrenceRule rule)
    {
        AppendFrequency(sb, rule);

        if (rule.ByWeekday is { Count: > 0 } days)
        {
            if (IsWorkWeek(days))
            {
                sb.Append(" on weekdays");
            }
            else
            {
                for (var i = 0; i < days.Count; i++)
                {
                    sb.Append(i == 0 ? " on " : ", ").Append(CultureInfo.InvariantCulture, $"{days[i]}");
                }
            }
        }

        if (rule.ByNWeekday is { Count: > 0 } nth)
        {
            for (var i = 0; i < nth.Count; i++)
            {
                sb.Append(i == 0 ? " on the " : ", ");
                AppendOrdinal(sb, nth[i].N);
                sb.Append(' ').Append(CultureInfo.InvariantCulture, $"{nth[i].Day}");
            }
        }

        if (rule.ByMonth is { Count: > 0 } months)
        {
            for (var i = 0; i < months.Count; i++)
            {
                sb.Append(i == 0 ? " in " : ", ").Append(CultureInfo.InvariantCulture, $"{months[i]}");
            }
        }

        if (rule.ByMonthDay is { Count: > 0 } monthDays)
        {
            for (var i = 0; i < monthDays.Count; i++)
            {
                sb.Append(i == 0 ? " on day " : ", ").Append(CultureInfo.InvariantCulture, $"{monthDays[i]}");
            }
        }
    }

    /// <summary>Adds how often a rule repeats, such as "weekly" or "every 3 days".</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="rule">The rule.</param>
    private static void AppendFrequency(StringBuilder sb, GuildScheduledEventRecurrenceRule rule)
    {
        var (once, unit) = rule.Frequency switch
        {
            GuildScheduledEventRecurrenceRuleFrequency.Daily => ("daily", " days"),
            GuildScheduledEventRecurrenceRuleFrequency.Weekly => ("weekly", " weeks"),
            GuildScheduledEventRecurrenceRuleFrequency.Monthly => ("monthly", " months"),
            _ => ("yearly", " years"),
        };

        if (rule.Interval <= 1)
        {
            sb.Append(once);
        }
        else if (rule.Interval == 2 && rule.Frequency == GuildScheduledEventRecurrenceRuleFrequency.Weekly)
        {
            sb.Append("every other week");
        }
        else
        {
            sb.Append("every ").Append(rule.Interval).Append(unit);
        }
    }

    /// <summary>Whether the days are Monday to Friday.</summary>
    /// <param name="days">The days of a rule.</param>
    /// <returns>True for five days, none of them at the weekend.</returns>
    private static bool IsWorkWeek(IReadOnlyList<GuildScheduledEventRecurrenceRuleWeekday> days)
    {
        if (days.Count != 5)
        {
            return false;
        }

        for (var i = 0; i < days.Count; i++)
        {
            if (days[i] > GuildScheduledEventRecurrenceRuleWeekday.Friday)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Adds "first" to "fourth", "last" for the fifth, or the number.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="n">Which one of the month.</param>
    private static void AppendOrdinal(StringBuilder sb, int n)
    {
        var word = n switch { 1 => "first", 2 => "second", 3 => "third", 4 => "fourth", 5 => "last", _ => null };
        if (word is null)
        {
            sb.Append(n);
        }
        else
        {
            sb.Append(word);
        }
    }
}
