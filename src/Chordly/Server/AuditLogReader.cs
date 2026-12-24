using System.Globalization;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Server;

/// <summary>Reads the audit log: the action filter, the paging request and the walk through the entries.</summary>
internal static class AuditLogReader
{
    /// <summary>The most entries one call returns, and the size of a page when entries are filtered here.</summary>
    public const int MaxEntries = 100;

    /// <summary>The most entries looked through for one target.</summary>
    public const int MaxScan = 1000;

    private const int ProgressStep = 100;

    /// <summary>Every audit-log event by name, built once.</summary>
    private static readonly (string, AuditLogEvent?)[] s_actionNames = [.. Enum.GetValues<AuditLogEvent>().Select(e => (e.ToString(), (AuditLogEvent?)e))];

    /// <summary>Reads an optional audit-log action name (such as <c>block_message</c>) into the matching event.</summary>
    /// <param name="actionType">The action name, or null.</param>
    /// <returns>The event, or null when none was given.</returns>
    public static AuditLogEvent? ParseAction(string? actionType)
    {
        if (string.IsNullOrWhiteSpace(actionType))
        {
            return null;
        }

        if (int.TryParse(actionType, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return (AuditLogEvent)number;
        }

        return ToolArguments.Choice(actionType, nameof(actionType), s_actionNames);
    }

    /// <summary>The paging request for Discord.</summary>
    /// <param name="userId">Only entries made by this user, or null.</param>
    /// <param name="action">Only this kind of action, or null.</param>
    /// <param name="before">Only entries older than this entry, or null.</param>
    /// <param name="targetId">The target that will be looked for, or null. Discord cannot filter by it, so full pages are asked for.</param>
    /// <param name="limit">How many entries were asked for.</param>
    /// <returns>The request.</returns>
    public static GuildAuditLogPaginationProperties Request(UserId? userId, AuditLogEvent? action, ulong? before, ulong? targetId, int limit)
    {
        var properties = new GuildAuditLogPaginationProperties { UserId = userId?.Value, ActionType = action, BatchSize = targetId is null ? limit : MaxEntries };
        if (before is { } from)
        {
            properties.From = from;
            properties.Direction = PaginationDirection.Before;
        }

        return properties;
    }

    /// <summary>
    /// Walks the log newest first until enough entries are found, keeping only those about <paramref name="targetId"/> when one is
    /// given and then looking no further than <see cref="MaxScan"/> entries. Reports progress while it looks for a target.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="request">The paging request.</param>
    /// <param name="targetId">The target to keep, or null for every entry.</param>
    /// <param name="limit">How many entries are enough.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The entries kept, how many were looked at, and the ID of the last one looked at.</returns>
    public static async Task<(List<RestAuditLogEntry> Entries, int Scanned, ulong LastScanned)> ScanAsync(
        RestClient rest, GuildId guildId, GuildAuditLogPaginationProperties request, ulong? targetId, int limit, CancellationToken cancellationToken)
    {
        var found = new List<RestAuditLogEntry>(limit);
        var scanned = 0;
        ulong lastScanned = 0;
        await foreach (var entry in rest.GetGuildAuditLogAsync(guildId.Value, request).WithCancellation(cancellationToken))
        {
            scanned++;
            lastScanned = entry.Id;
            if (targetId is not null && scanned % ProgressStep == 0 && CallProgress.WantsReport(cancellationToken))
            {
                await CallProgress.ReportAsync(scanned, MaxScan, $"Checked {scanned} audit log entries, {found.Count} match so far", cancellationToken);
            }

            // Discord can filter by target, but NetCord's audit log request has no such filter, so entries are checked here.
            if (targetId is null || entry.TargetId == targetId)
            {
                found.Add(entry);
            }

            if (found.Count >= limit || (targetId is not null && scanned >= MaxScan))
            {
                break;
            }
        }

        return (found, scanned, lastScanned);
    }
}
