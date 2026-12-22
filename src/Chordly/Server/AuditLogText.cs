using System.Globalization;
using System.Text;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Server;

/// <summary>The text of <c>get_audit_log</c>.</summary>
internal static class AuditLogText
{
    /// <summary>The entries found, one line each, with what to do to see more.</summary>
    /// <param name="entries">The entries, newest first.</param>
    /// <param name="targetId">The target they were filtered by, or null.</param>
    /// <param name="limit">How many entries were asked for.</param>
    /// <param name="scanned">How many entries were looked at.</param>
    /// <param name="lastScanned">ID of the last entry looked at.</param>
    /// <returns>The text.</returns>
    public static string Result(IReadOnlyList<RestAuditLogEntry> entries, ulong? targetId, int limit, int scanned, ulong lastScanned)
    {
        if (entries.Count == 0)
        {
            return targetId is null
                ? "No audit log entries found."
                : $"No audit log entries about {targetId.Value.ToString(CultureInfo.InvariantCulture)} in the {scanned.ToString(CultureInfo.InvariantCulture)} newest entries checked.";
        }

        var text = ListText.Build("audit log entries", entries.Count, entries, AppendEntry);
        if (targetId is not null && entries.Count < limit)
        {
            return $"{text}\nChecked the {scanned.ToString(CultureInfo.InvariantCulture)} newest entries{(scanned >= AuditLogReader.MaxScan ? "; older ones may match: pass before=" + lastScanned.ToString(CultureInfo.InvariantCulture) + " to go on" : string.Empty)}.";
        }

        return entries.Count >= limit ? $"{text}\nMore may follow: pass before={entries[^1].Id.ToString(CultureInfo.InvariantCulture)}." : text;
    }

    /// <summary>Adds one audit-log line: ID, time, who did it, what happened and to what.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="entry">The audit-log entry.</param>
    private static void AppendEntry(StringBuilder sb, RestAuditLogEntry entry)
    {
        sb.Append(CultureInfo.InvariantCulture, $"- {entry.Id} | {entry.CreatedAt:yyyy-MM-dd HH:mm}Z | ");
        if (entry.UserId is { } actor)
        {
            sb.Append(entry.Data.Users.TryGetValue(actor, out var user) ? user.Username : "user").Append(CultureInfo.InvariantCulture, $" ({actor})");
        }
        else
        {
            sb.Append("unknown");
        }

        sb.Append(" | ").Append(entry.ActionType);
        if (entry.TargetId is { } target)
        {
            sb.Append(CultureInfo.InvariantCulture, $" | target {target}");
        }

        if (entry.Options?.AutoModerationRuleName is { } rule)
        {
            sb.Append(" | rule ").Append(rule);
        }

        if (entry.Changes.Count > 0)
        {
            sb.Append(" | changed: ").AppendJoin(", ", entry.Changes.Keys);
        }

        if (!string.IsNullOrWhiteSpace(entry.Reason))
        {
            sb.Append(" | reason: ").Append(entry.Reason);
        }
    }
}
