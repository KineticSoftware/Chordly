using System.Text.Json.Nodes;
using Chordly.Events;

namespace Chordly.Tests.Live;

/// <summary>How the live run reads answers. These run without a server, so a changed wording is noticed before the next live run.</summary>
public class LiveReadingTests
{
    [Fact]
    public void A_section_Discord_refused_is_found_inside_a_successful_answer()
    {
        const string answer = "Server Name: Test\n\nTemplates: not available. Discord API error 403: Missing Access (Discord error 50001).\n\nWidget:\n - Enabled: False";

        Assert.Equal("Templates: not available. Discord API error 403: Missing Access (Discord error 50001).", LiveRun.RefusedPart(answer));
    }

    [Fact]
    public void A_list_an_invite_would_not_give_is_found()
        => Assert.Equal("Target users: not available (Discord said no)", LiveRun.RefusedPart("Invite\nTarget users: not available (Discord said no)"));

    [Fact]
    public void An_answer_with_every_part_has_nothing_refused()
        => Assert.Null(LiveRun.RefusedPart("Server Name: Test\nWidget:\n - Enabled: False, invite channel: none"));

    [Fact]
    public void The_ID_of_a_changed_occurrence_is_read_from_the_answer_that_made_it()
    {
        var answer = EventText.Occurrence(created: true, JsonNode.Parse("""{"event_exception_id":"100000000000000002","event_id":"100000000000000001","is_canceled":true}"""));

        Assert.Equal("100000000000000002", LiveSmokeTests.ExceptionId().Match(answer).Groups[1].Value);
    }
}
