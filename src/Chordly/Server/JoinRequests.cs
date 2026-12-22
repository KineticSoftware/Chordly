using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;

namespace Chordly.Server;

/// <summary>Requests to join a server that screens new members: listing them for <c>get_server</c> and answering one.</summary>
internal static class JoinRequests
{
    /// <summary>The most requests one listing asks for.</summary>
    public const int MaxListed = 25;

    private const int MaxRejectionReason = 160;

    /// <summary>Reads the join request status parameter; submitted requests are the ones waiting for review.</summary>
    /// <param name="status">The status given, or null.</param>
    /// <returns>The status in the form Discord uses.</returns>
    public static string ParseStatus(string? status)
    {
        var word = status is null ? "SUBMITTED" : status.Trim().ToUpperInvariant();
        return word is "STARTED" or "SUBMITTED" or "APPROVED" or "REJECTED"
            ? word
            : throw new McpException("joinRequestStatus must be SUBMITTED, STARTED, APPROVED or REJECTED.");
    }

    /// <summary>The join requests section of <c>get_server</c>.</summary>
    /// <param name="answer">Discord's answer to the listing, or null.</param>
    /// <param name="status">The status that was asked for.</param>
    /// <returns>The section body.</returns>
    public static string Describe(JsonNode? answer, string status)
    {
        var requests = answer?["guild_join_requests"] as JsonArray ?? [];
        if (requests.Count == 0)
        {
            return $" - none with status {status}";
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $" - {requests.Count} shown with status {status} (total {answer?["total"] ?? requests.Count})");
        foreach (var request in requests)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n - Request {request?["id"]} | {request?["user"]?["username"]} (ID: {request?["user_id"]}) | sent {request?["created_at"]}");
            if (request?["rejection_reason"] is { } reason)
            {
                sb.Append(CultureInfo.InvariantCulture, $" | rejected: {reason}");
            }
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>The body that approves or rejects a request.</summary>
    /// <param name="action">approve or reject.</param>
    /// <param name="rejectionReason">Why it is rejected, or null.</param>
    /// <returns>The body, and whether it approves.</returns>
    public static (JsonObject Body, bool Approves) Review(string action, string? rejectionReason)
    {
        var decision = ToolArguments.Choice(action, nameof(action), ("approve", "APPROVED"), ("reject", "REJECTED"));
        if (rejectionReason is not null && decision != "REJECTED")
        {
            throw new McpException("rejectionReason only goes with action reject.");
        }

        if (rejectionReason is { Length: > MaxRejectionReason })
        {
            throw new McpException($"rejectionReason can be at most {MaxRejectionReason} characters.");
        }

        var body = new JsonObject { ["action"] = decision };
        if (!string.IsNullOrWhiteSpace(rejectionReason))
        {
            body["rejection_reason"] = rejectionReason.Trim();
        }

        return (body, decision == "APPROVED");
    }

    /// <summary>What <c>review_join_request</c> says when it is done.</summary>
    /// <param name="answer">Discord's answer, or null.</param>
    /// <param name="approved">Whether the request was approved.</param>
    /// <param name="requestId">ID of the request.</param>
    /// <returns>The text.</returns>
    public static string Reviewed(JsonNode? answer, bool approved, ulong requestId)
    {
        var who = answer?["user"]?["username"]?.GetValue<string>() ?? answer?["user_id"]?.GetValue<string>() ?? "the applicant";
        return $"{(approved ? "Approved" : "Rejected")} join request {requestId.ToString(CultureInfo.InvariantCulture)} from {who}.";
    }
}
