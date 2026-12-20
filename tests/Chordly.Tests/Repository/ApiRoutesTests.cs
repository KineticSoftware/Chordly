using Chordly.Tests.Support;

namespace Chordly.Tests.Repository;

/// <summary>The matching that the end-of-run route audit (<see cref="ApiRouteAudit"/>) relies on (R-095).</summary>
public class ApiRoutesTests
{
    private static readonly ApiRoutes.Operation[] Spec =
    [
        new("GET", "/channels/{channel_id}/messages/{message_id}", "get_message"),
        new("GET", "/channels/{channel_id}/messages/pins", "list_pins"),
        new("DELETE", "/channels/{channel_id}/messages/{message_id}", "delete_message"),
        new("PUT", "/channels/{channel_id}/messages/{message_id}/reactions/{emoji_name}/@me", "add_my_message_reaction"),
    ];

    [Fact]
    public void A_request_counts_for_the_closest_operation_only()
    {
        var called = ApiRoutes.Called(["GET /channels/1/messages/pins"], Spec);

        Assert.Equal(["list_pins"], called);
    }

    [Fact]
    public void Ids_fill_the_placeholders_and_the_method_has_to_match()
    {
        var called = ApiRoutes.Called(["GET /channels/1/messages/22", "DELETE /channels/1/messages/22", "POST /channels/1/messages/22"], Spec);

        Assert.Equal(["delete_message", "get_message"], called.Order());
    }

    [Fact]
    public void An_encoded_emoji_is_one_segment()
    {
        var called = ApiRoutes.Called(["PUT /channels/1/messages/22/reactions/%F0%9F%91%8D/@me"], Spec);

        Assert.Equal(["add_my_message_reaction"], called);
    }

    [Fact]
    public void A_request_to_a_route_outside_the_spec_calls_nothing()
        => Assert.Empty(ApiRoutes.Called(["GET /nowhere"], Spec));

    [Fact]
    public void The_claimed_operations_are_the_rows_that_name_a_tool()
    {
        var claimed = ApiRouteAudit.ClaimedOperations();

        Assert.Contains("get_guild", claimed);
        Assert.DoesNotContain("create_lobby", claimed);
        Assert.DoesNotContain("get_gateway", claimed);
    }
}
