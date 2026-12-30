using System.Text.Json.Nodes;
using Chordly.Server;

namespace Chordly.Tests.Server;

/// <summary>Listing requests to join a server and answering one.</summary>
public class JoinRequestsTests
{
    [Theory]
    [InlineData(null, "SUBMITTED")]
    [InlineData(" rejected ", "REJECTED")]
    [InlineData("Approved", "APPROVED")]
    public void The_status_is_read_in_any_case(string? given, string expected)
        => Assert.Equal(expected, JoinRequests.ParseStatus(given));

    [Fact]
    public void A_listing_without_a_total_counts_what_is_shown_and_gives_the_rejection_reason()
    {
        var answer = JsonNode.Parse("""
            {"guild_join_requests":[{"id":"9","user_id":"5","created_at":"2026-12-01","rejection_reason":"Too new","user":{"username":"dana"}}]}
            """);

        Assert.Equal(
            " - 1 shown with status REJECTED (total 1)\n - Request 9 | dana (ID: 5) | sent 2026-12-01 | rejected: Too new",
            JoinRequests.Describe(answer, "REJECTED"));
        Assert.Equal(" - none with status SUBMITTED", JoinRequests.Describe(null, "SUBMITTED"));
    }

    [Fact]
    public void A_blank_rejection_reason_is_not_sent()
    {
        var (body, approves) = JoinRequests.Review("reject", "   ");

        Assert.False(approves);
        Assert.Equal("""{"action":"REJECTED"}""", body.ToJsonString());
    }

    [Theory]
    [InlineData("""{"user":{"username":"dana"},"user_id":"5"}""", "dana")]
    [InlineData("""{"user_id":"5"}""", "5")]
    [InlineData("{}", "the applicant")]
    public void The_answer_names_whoever_it_can(string json, string who)
        => Assert.Equal($"Approved join request 9 from {who}.", JoinRequests.Reviewed(JsonNode.Parse(json), true, 9));
}
