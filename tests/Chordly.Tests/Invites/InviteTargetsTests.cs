using System.Net;
using Chordly.Invites;
using Chordly.Tests.Support;
using ModelContextProtocol;

namespace Chordly.Tests.Invites;

/// <summary>Who an invite is restricted to.</summary>
public class InviteTargetsTests
{
    [Fact]
    public void Only_one_kind_of_change_at_a_time()
    {
        InviteTargets.Check([1], [2], []);
        InviteTargets.Check([], [], [1]);

        Assert.Throws<McpException>(() => InviteTargets.Check([], [], []));
        Assert.Throws<McpException>(() => InviteTargets.Check([1], [], [2]));
        Assert.Throws<McpException>(() => InviteTargets.Check([], [1], [2]));
        Assert.Throws<McpException>(() => InviteTargets.Check([1, 2], [2], []));
    }

    [Fact]
    public async Task One_user_has_their_own_route_and_several_go_in_bulk()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Put, "/invites/abc123/target-users/1", string.Empty, HttpStatusCode.NoContent)
            .On(HttpMethod.Post, "/invites/abc123/target-users/bulk-delete", string.Empty, HttpStatusCode.NoContent);

        await InviteTargets.ApplyAsync(discord.CreateClient(), "abc123", [1], [2, 3], [], TestContext.Current.CancellationToken);

        Assert.Equal([HttpMethod.Put, HttpMethod.Post], discord.Requests.Select(r => r.Method));
        Assert.Equal("""{"user_ids":["2","3"]}""", discord.Requests[1].Body);
    }

    [Fact]
    public async Task A_new_list_replaces_the_old_one_in_one_request()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Put, "/invites/abc123/target-users", string.Empty, HttpStatusCode.NoContent);

        await InviteTargets.ApplyAsync(discord.CreateClient(), "abc123", [], [], [7, 8], TestContext.Current.CancellationToken);

        Assert.Contains("7\r\n8\r\n", Assert.Single(discord.Requests).Body, StringComparison.Ordinal);
    }
}
