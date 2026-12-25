using System.Net;
using Chordly.Events;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Events;

/// <summary>Changes to single occurrences.</summary>
public class EventExceptionsTests
{
    private const string Time = "2027-01-15T18:00:00Z";

    [Fact]
    public void A_new_change_needs_the_original_time_and_an_edit_refuses_it()
    {
        Assert.Equal("""{"original_scheduled_start_time":"2027-01-15T18:00:00Z"}""", EventExceptions.Read(true, Time, null, null, null).ToJsonString());
        Assert.Equal("""{"scheduled_end_time":null,"is_canceled":true}""", EventExceptions.Read(false, null, null, " ", true).ToJsonString());
        Assert.Throws<McpException>(() => EventExceptions.Read(true, " ", null, null, null));
        Assert.Throws<McpException>(() => EventExceptions.Read(false, Time, null, null, true));
        Assert.Throws<McpException>(() => EventExceptions.Read(false, null, null, null, null));
    }

    [Fact]
    public async Task A_change_is_created_edited_and_removed_on_the_events_exceptions()
    {
        var route = $"/guilds/{GuildId}/scheduled-events/5/exceptions";
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Post, route, "{}")
            .On(HttpMethod.Patch, route + "/7", "{}")
            .On(HttpMethod.Delete, route + "/7", string.Empty, HttpStatusCode.NoContent);
        var rest = discord.CreateClient();
        var token = TestContext.Current.CancellationToken;

        await EventExceptions.SendAsync(rest, new(GuildId), new(5), null, [], token);
        await EventExceptions.SendAsync(rest, new(GuildId), new(5), new(7), [], token);
        await EventExceptions.DeleteAsync(rest, new(GuildId), new(5), new(7), token);

        Assert.Equal([HttpMethod.Post, HttpMethod.Patch, HttpMethod.Delete], discord.Requests.Select(r => r.Method));
    }
}
