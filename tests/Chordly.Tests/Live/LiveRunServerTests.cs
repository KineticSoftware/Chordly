using System.Net;
using System.Text.Json.Nodes;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

public class LiveRunServerTests
{
    [Fact]
    public void The_first_missing_text_is_reported_by_what_it_is()
    {
        Assert.Null(LiveRun.NotShown("one two", [("the first", "one"), ("the second", "two")]));
        Assert.Equal("the second", LiveRun.NotShown("one", [("the first", "one"), ("the second", "secret")]));
    }

    [Fact]
    public async Task A_missing_text_fails_the_step_without_the_answer_in_the_report()
    {
        var run = await RunAsync(new LiveServerFake(), run => run.ShowsAsync("get_server", "a name", [("the name", "Another name")], tries: 2));

        var step = Assert.Single(run.Steps);
        Assert.Equal(Outcome.Failed, step.Outcome);
        Assert.Equal("The answer does not show the name.", step.Note);
    }

    [Fact]
    public async Task What_shows_only_later_is_asked_for_again()
    {
        var fake = new LiveServerFake();
        var asked = 0;
        fake.Discord.Override = Later(fake.Discord.Override!);

        var run = await RunAsync(fake, run => run.ShowsSoonAsync("get_bans", "a user", ["is not banned"], ("userId", "111111111111111111")));

        Assert.Equal(Outcome.Passed, Assert.Single(run.Steps).Outcome);
        Assert.Equal(3, asked);

        Func<FakeDiscordHandler.Recorded, HttpResponseMessage?> Later(Func<FakeDiscordHandler.Recorded, HttpResponseMessage?> answer)
            => request => request.PathAndQuery.Contains("/bans/", StringComparison.Ordinal) && ++asked < 3
                ? new(HttpStatusCode.Forbidden) { Content = new StringContent(FakeDiscordHandler.Error(50013, "Missing Permissions"), null, "application/json") }
                : answer(request);
    }

    [Fact]
    public async Task A_check_that_Discord_refuses_is_a_failed_line_and_not_the_end()
    {
        JsonNode? answer = new JsonObject();
        var run = await RunAsync(new LiveServerFake(), async run => answer = await run.LeftBehindAsync("save_role", "the role", () => throw new HttpRequestException("gone"), ("name", "x")));

        Assert.Null(answer);
        Assert.Equal(new LiveStep("save_role", "the role", Outcome.Failed, "Discord did not answer the check: gone"), Assert.Single(run.Steps));
    }

    [Theory]
    [InlineData("1024", "524288")]
    [InlineData("524288", "256")]
    [InlineData("528640", null)]
    [InlineData("8", null)]
    public void A_permission_is_picked_that_the_bot_does_not_have(string permissions, string? expected)
    {
        var roles = new JsonArray(new JsonObject { ["id"] = "1", ["permissions"] = permissions }, new JsonObject { ["id"] = "2", ["permissions"] = "8" });

        Assert.Equal(expected, LiveSmokeTests.NotHeld(roles, ["1", "3"]));
        Assert.Null(LiveSmokeTests.NotHeld(null, ["1", "3"]));
    }

    [Fact]
    public async Task The_server_is_named_until_a_call_that_did_so_has_worked()
    {
        const string One = "111111111111111111";
        (string, object?)[] bare = [("userId", One)], named = [.. bare, ("guildId", GuildId.ToString())], other = [("guildId", "5")];
        await RunAsync(new LiveServerFake(), async run =>
        {
            Assert.Equal(named, await run.WithServerAsync("get_bans", bare));
            Assert.Equal(other, await run.WithServerAsync("get_bans", other));
            Assert.Equal(bare, await run.WithServerAsync("read_messages", bare)); // takes no server

            await run.ShowsAsync("get_bans", "a user", ["is not banned"], ("userId", One));

            Assert.Equal(bare, await run.WithServerAsync("get_bans", bare));
        });
    }

    [Fact]
    public async Task What_either_bot_uses_counts_and_what_is_only_previewed_does_not()
    {
        await using var server = await TestMcpServer.StartAsync(new LiveServerFake().Discord, GuildId.ToString());
        await using var preview = await TestMcpServer.StartAsync(new LiveServerFake().Discord, GuildId.ToString());
        var run = LiveRun.Rehearse(server.Client, preview.Client, GuildId.ToString());

        await run.TestBot(TimeSpan.Zero).ShowsAsync("get_bans", "a user", ["is not banned"], ("userId", "111111111111111111"));
        await run.PreviewAsync("list_roles", "previewed");

        Assert.True(run.Coverage.IsUsed("get_bans.userId"));
        Assert.False(run.Coverage.IsUsed("list_roles"));
    }

    private static async Task<LiveRun> RunAsync(LiveServerFake fake, Func<LiveRun, Task> steps)
    {
        await using var server = await TestMcpServer.StartAsync(fake.Discord, GuildId.ToString());
        var run = LiveRun.Rehearse(server.Client, server.Client, GuildId.ToString());
        await steps(run);
        return run;
    }
}
