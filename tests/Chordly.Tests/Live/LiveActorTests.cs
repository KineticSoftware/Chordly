using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>What the run makes of an answer to one of its two bots.</summary>
public class LiveActorTests
{
    private const string Lack = "Discord error 50013: Missing Permissions. The bot lacks a permission. This tool needs: View Channels, Manage Webhooks (also Manage Messages in some cases). Also check the channel.";

    [Fact]
    public void An_answer_must_hold_every_text_and_no_unwanted_one()
    {
        Assert.Equal((Outcome.Passed, string.Empty), LiveActor.JudgeAnswer(false, "one two", ["one", "two"], ["three"]));
        Assert.Equal((Outcome.Failed, "The answer does not hold \"three\"."), LiveActor.JudgeAnswer(false, "one two", ["one", "three"], []));
        Assert.Equal((Outcome.Failed, "The answer still holds \"two\"."), LiveActor.JudgeAnswer(false, "one two", ["one"], ["two"]));
        Assert.Equal((Outcome.Failed, "Discord error 10003"), LiveActor.JudgeAnswer(true, "Discord error 10003", ["Discord"], []));
        Assert.Equal((Outcome.NoPermission, Lack), LiveActor.JudgeAnswer(true, Lack, [], []));
    }

    [Theory]
    [InlineData(Lack, "Manage Webhooks", true)]
    [InlineData(Lack, "Manage Messages", true)]
    [InlineData(Lack, "Manage", false)]
    [InlineData("Discord error 50001: Missing Access. this tool may need: View Channels. See docs/PERMISSIONS.md.", "View Channels", true)]
    [InlineData("Discord error 50013: Manage Webhooks", "Manage Webhooks", false)]
    public void The_error_must_name_the_permission_in_its_list(string error, string label, bool named)
    {
        Assert.Equal(named, LiveActor.Names(error, label));
        Assert.Equal(named ? Outcome.Expected : Outcome.Failed, LiveActor.JudgeLack(true, error, "it was not given.", label).Outcome);
    }

    [Fact]
    public void Only_the_refusal_of_a_permission_counts_as_one()
    {
        Assert.Equal((Outcome.Failed, "Discord did not refuse this without Manage Webhooks."), LiveActor.JudgeLack(false, "Created", "why.", "Manage Webhooks"));
        Assert.Equal(Outcome.Failed, LiveActor.JudgeLack(true, "Discord error 10003: Unknown Channel. This tool needs: Manage Webhooks.", "why.", "Manage Webhooks").Outcome);
        Assert.Contains("why. Discord answered 50013", LiveActor.JudgeLack(true, Lack, "why.", "Manage Webhooks").Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Calls_are_kept_in_the_report_and_asked_again_when_they_may_be()
    {
        var asked = 0;
        var discord = new FakeDiscordHandler().On(
            HttpMethod.Get, $"/guilds/{GuildId}/bans/1", _ => ++asked < 3 ? (System.Net.HttpStatusCode.NotFound, FakeDiscordHandler.Error(10026, "Unknown Ban")) : (System.Net.HttpStatusCode.OK, FakeDiscordHandler.BanJson(1, "a", "b")));
        await using var server = await TestMcpServer.StartAsync(discord, GuildId.ToString());
        var run = LiveRun.ForSteps(server.Client, GuildId.ToString());
        var actor = new LiveActor(run, server.Client, TimeSpan.Zero);

        Assert.NotNull(await actor.ShowsAsync("get_bans", "not banned", ["is not banned."], ("userId", "1")));
        Assert.NotNull(await actor.ShowsSoonAsync("get_bans", "banned", ["is banned."], ("userId", "1")));
        Assert.Null(await actor.ShowsAsync("get_bans", "wrong", ["nothing of the kind"], ("userId", "1")));
        await actor.RefusedAsync("unban_member", "refused", "a reason.", ["Discord"], ("userId", "2"));
        Assert.False(await actor.LacksPermissionAsync("get_bans", "allowed", "a reason.", "Ban Members", ("userId", "1")));

        Assert.Equal([Outcome.Passed, Outcome.Passed, Outcome.Failed, Outcome.Expected, Outcome.Failed], run.Steps.Select(step => step.Outcome));
    }
}
