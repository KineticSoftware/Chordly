using System.Globalization;
using System.Text.Json.Nodes;
using System.Text;
using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Events;

/// <summary>How scheduled events, their occurrences and the people interested in them are written for the model.</summary>
internal static class EventText
{
    /// <summary>Lists events, one line each, or says there are none.</summary>
    /// <param name="events">The events.</param>
    /// <returns>The text.</returns>
    public static string List(IReadOnlyList<GuildScheduledEvent> events)
        => events.Count == 0
            ? "No scheduled events found on this server."
            : ListText.Build("scheduled events", events.Count, events, static (sb, e) => Describe(sb.Append("- "), e));

    /// <summary>One event: name, ID, type, status, start, and what else it has.</summary>
    /// <param name="scheduled">The event.</param>
    /// <returns>The line.</returns>
    public static string One(GuildScheduledEvent scheduled)
    {
        var sb = StringBuilders.Rent();
        Describe(sb, scheduled);
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Lists the users interested in an event.</summary>
    /// <param name="users">The users.</param>
    /// <returns>The text.</returns>
    public static string Interested(IReadOnlyList<GuildScheduledEventUser> users)
        => users.Count == 0
            ? "No users are interested in this event."
            : ListText.Build(
                "interested users",
                users.Count,
                users,
                static (sb, u) => sb.Append("- ").Append(u.User.Username).Append(" (ID: ").Append(u.User.Id).Append(')'));

    /// <summary>Lists the users interested in one changed occurrence, as Discord sent them.</summary>
    /// <param name="users">The users.</param>
    /// <returns>The text.</returns>
    public static string InterestedInOccurrence(JsonArray users)
    {
        if (users.Count == 0)
        {
            return "No users are interested in this occurrence.";
        }

        var sb = StringBuilders.Rent();
        sb.Append("Retrieved ").Append(users.Count).Append(" users interested in this occurrence:");

        // By index: a JSON array is not a read-only list, and copying it or enumerating it would allocate.
        for (var i = 0; i < users.Count; i++)
        {
            var user = users[i];
            sb.Append(CultureInfo.InvariantCulture, $"\n- {user?["user"]?["username"]} (ID: {user?["user_id"]})");
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>How many are interested in an event and in each of the changed occurrences asked about.</summary>
    /// <param name="answer">Discord's answer.</param>
    /// <param name="exceptions">The occurrences asked about.</param>
    /// <returns>The lines, each starting with a line break, to follow the event's line.</returns>
    public static string Counts(JsonNode? answer, List<ulong> exceptions)
    {
        var counts = answer?["guild_scheduled_event_exception_counts"] as JsonObject;
        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $"\n  • Interested in the whole event: {answer?["guild_scheduled_event_count"]}");
        foreach (var exception in exceptions)
        {
            var key = exception.ToString(CultureInfo.InvariantCulture);
            sb.Append("\n  • Interested in changed occurrence ").Append(key).Append(": ");
            AppendOr(sb, counts?[key], "0");
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The answer after an event was created.</summary>
    /// <param name="created">The new event.</param>
    /// <returns>The text.</returns>
    public static string Created(GuildScheduledEvent created)
        => string.Create(CultureInfo.InvariantCulture, $"Created scheduled event: {created.Name} (ID: {created.Id}) starting {created.ScheduledStartTime:u}");

    /// <summary>The answer after a repeating event was created.</summary>
    /// <param name="answer">The new event as Discord sent it.</param>
    /// <param name="repeat">The repeat word.</param>
    /// <returns>The text.</returns>
    public static string CreatedRepeating(JsonNode? answer, string repeat)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"Created scheduled event: {answer?["name"]} (ID: {answer?["id"]}) starting {answer?["scheduled_start_time"]}, repeating {RepeatRules.Name(repeat)}");

    /// <summary>The answer after an event was edited.</summary>
    /// <param name="updated">The event as it is now.</param>
    /// <returns>The text.</returns>
    public static string Updated(GuildScheduledEvent updated)
        => string.Create(CultureInfo.InvariantCulture, $"Updated scheduled event: {updated.Name} (ID: {updated.Id}), status {updated.Status}");

    /// <summary>The answer after an event was edited together with how it repeats.</summary>
    /// <param name="answer">The event as Discord sent it.</param>
    /// <param name="repeat">The repeat word.</param>
    /// <returns>The text.</returns>
    public static string UpdatedRepeating(JsonNode? answer, string repeat)
    {
        var status = answer?["status"] is { } value ? ((GuildScheduledEventStatus)value.GetValue<int>()).ToString() : "unknown";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Updated scheduled event: {answer?["name"]} (ID: {answer?["id"]}), status {status}, repeating {RepeatRules.Name(repeat)}");
    }

    /// <summary>The answer after one occurrence was changed.</summary>
    /// <param name="created">Whether the change is new.</param>
    /// <param name="answer">The change as Discord sent it.</param>
    /// <returns>The text.</returns>
    public static string Occurrence(bool created, JsonNode? answer)
    {
        var sb = StringBuilders.Rent();
        sb.Append(created ? "Created" : "Updated").Append(CultureInfo.InvariantCulture, $" changed occurrence {answer?["event_exception_id"]} of event {answer?["event_id"]}:")
            .Append(" starts ");
        AppendOr(sb, answer?["scheduled_start_time"], "as scheduled");
        sb.Append(", ends ");
        AppendOr(sb, answer?["scheduled_end_time"], "as scheduled");
        sb.Append(CultureInfo.InvariantCulture, $", canceled: {answer?["is_canceled"]}");
        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Adds a value, or the text for a missing one.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="value">The value, or null.</param>
    /// <param name="missing">What to write without one.</param>
    private static void AppendOr(StringBuilder sb, JsonNode? value, string missing)
    {
        if (value is null)
        {
            sb.Append(missing);
        }
        else
        {
            sb.Append(CultureInfo.InvariantCulture, $"{value}");
        }
    }

    /// <summary>Adds what is known about an event.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="scheduled">The event.</param>
    private static void Describe(StringBuilder sb, GuildScheduledEvent scheduled)
    {
        sb.Append(scheduled.Name).Append(" (ID: ").Append(scheduled.Id)
            .Append(CultureInfo.InvariantCulture, $") | {scheduled.EntityType} | {scheduled.Status} | Starts: {scheduled.ScheduledStartTime:u}");
        if (scheduled.Location is { Length: > 0 } where)
        {
            sb.Append(" | Location: ").Append(where);
        }

        if (scheduled.RecurrenceRule is { } rule)
        {
            sb.Append(" | Repeats: ");
            RepeatRules.Append(sb, rule);
        }

        if (scheduled.UserCount is { } interested)
        {
            sb.Append(" | Interested: ").Append(interested);
        }
    }
}
