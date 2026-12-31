using System.Net;
using System.Text.Json.Nodes;
using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Hosting.Setup;
using Chordly.Tests.Support;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Live;

/// <summary>
/// The steps of the live run with a second bot, against a made-up server: every text they look for is one the tools write, nothing
/// is left, nobody but the ban target is banned, and the member bot is put back also when a step goes wrong.
/// </summary>
public class LiveMembersRehearsalTests
{
    private const string Bot = LiveMembersFake.Bot, Member = LiveMembersFake.Member, Target = LiveMembersFake.Target;

    [Fact]
    public async Task Every_step_passes_and_everything_is_put_back_also_what_a_killed_run_left()
    {
        var fake = new LiveMembersFake();
        fake.Bans[Target] = "left";
        var role = "600000000000000001";
        fake.Roles[role] = JsonNode.Parse(FakeDiscordHandler.RoleJson(600000000000000001, "chordly-live-members-grant", permissions: 4))!.AsObject();
        var member = fake.Members[Member];
        member["roles"] = new JsonArray(role);
        member["nick"] = "left";
        member["communication_disabled_until"] = "2099-01-01T00:00:00+00:00";
        member["flags"] = (int)GuildUserFlags.BypassesVerification;
        var flags = fake.BotFlags;

        var run = await RehearseAsync(fake);

        AssertNoFailure(run);
        Assert.DoesNotContain(run.Steps, step => step.Outcome == Outcome.Skipped);
        Assert.Equal((LiveRoleLimits.MembersNew, LiveRoleLimits.MembersEdits), LiveRoleLimitsTests.Count(fake.ByBot));
        fake.Roles.Remove(role); // the sweep at the start of the whole run removes such a role itself
        Assert.Equal(0, fake.Left);
        Assert.Equal(flags, fake.BotFlags);
        AssertPutBack(fake);
    }

    [Fact]
    public async Task Without_edits_of_roles_the_rest_is_still_checked_and_the_report_says_what_is_not()
    {
        var fake = new LiveMembersFake();

        var run = await RehearseAsync(fake, noRoleEdits: "none left");

        AssertNoFailure(run);
        var skipped = run.Steps.Where(step => step.Outcome == Outcome.Skipped).ToList();
        Assert.NotEmpty(skipped);
        Assert.All(skipped, step => Assert.EndsWith(": none left", step.Note, StringComparison.Ordinal));
        Assert.Equal((LiveRoleLimits.MembersNew, 0), LiveRoleLimitsTests.Count(fake.ByBot));
        Assert.Contains(run.Steps, step => step.Tool == "delete_message" && step.Step.StartsWith("somebody else's, with ", StringComparison.Ordinal));
        Assert.Equal(0, fake.Left);
        AssertPutBack(fake);
    }

    [Fact]
    public async Task An_edit_of_the_role_whose_answer_was_lost_is_made_up_for()
    {
        var fake = new LiveMembersFake();
        var answer = fake.ByBot.Override!;
        List<string> given = [];
        fake.ByBot.Override = request =>
        {
            var answered = answer(request);
            if (request.Method != HttpMethod.Patch || !request.PathAndQuery.Contains("/roles/", StringComparison.Ordinal))
            {
                return answered;
            }

            given.Add((string)JsonNode.Parse(request.Body!)!["permissions"]!);
            return given.Count == 1 ? new(HttpStatusCode.InternalServerError) : answered; // done all the same
        };

        var run = await RehearseAsync(fake);

        Assert.Single(run.Steps, LiveRun.Fails);
        Assert.NotEqual("0", given[0]);
        Assert.Equal("0", given[1]);
        AssertPutBack(fake);
    }

    [Fact]
    public async Task One_refused_step_does_not_stop_the_rest_or_the_putting_back()
    {
        var fake = new LiveMembersFake(everyone: Permissions.ManageChannels);
        var answer = fake.ByBot.Override!;
        fake.ByBot.Override = request => request.Method == HttpMethod.Post && request.PathAndQuery.EndsWith("/threads", StringComparison.Ordinal)
            ? new(HttpStatusCode.Forbidden) { Content = new StringContent(FakeDiscordHandler.Error(50013, "Missing Permissions"), null, "application/json") }
            : answer(request);

        var run = await RehearseAsync(fake);

        Assert.All(run.Steps.Where(LiveRun.Fails), step => Assert.Equal("Missing Permissions (Discord error 50013)", step.Note));
        Assert.Contains(run.Steps, LiveRun.Fails);
        Assert.Equal(["a channel, without Manage Channels: every member of the test server has that permission"], run.Steps.Where(step => step.Outcome == Outcome.Skipped).Select(step => step.Note));
        Assert.Contains(run.Steps, step => step.Tool == "save_automod_rule" && step.Step == "a bot's message is let through" && step.Outcome == Outcome.Passed);
        Assert.Equal(0, fake.Left);
        AssertPutBack(fake);
    }

    [Fact]
    public async Task A_ban_target_that_is_a_member_is_not_banned()
    {
        var fake = new LiveMembersFake();
        fake.Members[Target] = JsonNode.Parse(FakeDiscordHandler.MemberJson(ulong.Parse(Target), "somebody", bot: true, roles: ""))!.AsObject();

        var run = await RehearseAsync(fake, bansOnly: true);

        var step = Assert.Single(run.Steps);
        Assert.Equal((Outcome.Failed, "CHORDLY_LIVE_BAN_USER_ID names a member of the test server. Nobody was banned."), (step.Outcome, step.Note));
        Assert.DoesNotContain(fake.ByBot.Requests, request => request.PathAndQuery.Contains("ban", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_intent_of_the_test_bot_is_only_switched_when_no_other_part_needs_its_connection()
    {
        var fake = new LiveMembersFake();
        var answer = fake.ByBot.Override!;
        LiveRun? run = null;
        List<bool> isFree = [];
        fake.ByBot.Override = request =>
        {
            if (request.Method == HttpMethod.Patch && request.PathAndQuery.EndsWith("/applications/@me", StringComparison.Ordinal))
            {
                isFree.Add(run!.Turns.TakeAsync(LiveTurns.Connection, () => Task.CompletedTask).IsCompleted);
            }

            return answer(request);
        };

        await RehearseAsync(fake, prepare: started => run = started);

        Assert.Equal([false, false], isFree); // on and off again
    }

    [Fact]
    public async Task No_list_is_banned_when_the_made_up_user_exists()
    {
        var fake = new LiveMembersFake { NobodyExists = true };

        var run = await RehearseAsync(fake, bansOnly: true);

        Assert.DoesNotContain(run.Steps, LiveRun.Fails);
        Assert.Contains(run.Steps, step => step.Outcome == Outcome.Skipped);
        Assert.DoesNotContain(fake.ByBot.Requests, request => request.PathAndQuery.EndsWith("/bulk-ban", StringComparison.Ordinal));
        Assert.Empty(fake.Bans);
    }

    [Theory]
    [InlineData(false, Outcome.Skipped)]
    [InlineData(true, Outcome.Failed)]
    public async Task A_bot_that_is_not_set_up_fails_only_the_workflow(bool inActions, object outcome)
    {
        var fake = new LiveMembersFake();
        await using var server = await TestMcpServer.StartAsync(fake.ByBot, GuildId.ToString(), configure: o => o.AllowedGuildIds = GuildId.ToString());
        var run = LiveRun.ForSteps(server.Client, GuildId.ToString());

        LiveSmokeTests.MissingBot(run, inActions, "ban_member", LiveAccounts.BanVariable, value: null);
        LiveSmokeTests.MissingBot(run, inActions, "edit_member", LiveAccounts.MemberVariable, value: "1");

        var step = Assert.Single(run.Steps);
        Assert.Equal(outcome, step.Outcome);
        Assert.StartsWith("CHORDLY_LIVE_BAN_USER_ID is not set", step.Note, StringComparison.Ordinal);
    }

    private static void AssertNoFailure(LiveRun run)
    {
        var failed = run.Steps.Where(LiveRun.Fails).Select(step => $"{step.Tool} | {step.Step} | {step.Outcome} | {step.Note}").ToList();
        Assert.True(failed.Count == 0, string.Join('\n', failed));
    }

    private static void AssertPutBack(LiveMembersFake fake)
    {
        var member = fake.Members[Member];
        Assert.Empty(member["roles"]!.AsArray());
        Assert.Null(member["nick"]);
        Assert.Null(member["communication_disabled_until"]);
        Assert.Equal(0, (int)member["flags"]!);
        Assert.Equal(fake.Everyone, fake.MemberPermissions);
    }

    private static async Task<LiveRun> RehearseAsync(LiveMembersFake fake, bool bansOnly = false, string? noRoleEdits = null, Action<LiveRun>? prepare = null)
    {
        await using var byBot = await TestMcpServer.StartAsync(fake.ByBot, GuildId.ToString(), configure: o => o.AllowedGuildIds = GuildId.ToString());
        await using var byMember = await TestMcpServer.StartAsync(fake.ByMember, GuildId.ToString(), configure: o => o.AllowedGuildIds = GuildId.ToString());
        using var botRest = fake.ByBot.CreateClient();
        using var memberRest = fake.ByMember.CreateClient();
        using var voice = new FakeGateway(new FakeDiscordHandler());
        using var presence = new FakeGateway(new FakeDiscordHandler());
        fake.Voice = voice;
        var pause = TimeSpan.FromMilliseconds(5);
        var run = LiveRun.ForSteps(byBot.Client, GuildId.ToString());
        prepare?.Invoke(run);
        if (noRoleEdits is not null)
        {
            run.LeaveOutRoleEdits(noRoleEdits);
        }

        if (bansOnly)
        {
            await new LiveSmokeTests.BanSteps(run, run.TestBot(pause), botRest, Bot, Target).RunAsync();
            return run;
        }

        await new LiveSmokeTests.MemberSteps(new LiveSmokeTests.MemberStage
        {
            Run = run,
            Pause = pause,
            Bot = Bot,
            Member = Member,
            BanTarget = Target,
            BotRest = botRest,
            MemberRest = memberRest,
            ByBot = run.TestBot(TimeSpan.Zero),
            ByMember = new LiveActor(run, byMember.Client, TimeSpan.Zero),
            JoinVoiceAsync = () => ConnectAsync(voice, () => LiveVoice.ConnectAsync(voice, FakeDiscordHandler.Token, GuildId.ToString())),
            ListenAsync = () => ConnectAsync(presence, () => LivePresence.ConnectAsync(presence, FakeDiscordHandler.Token)),
            AppearAsync = (status, text) =>
            {
                presence.Push(LivePresenceTests.Shown(Member, status, text));
                return Task.FromResult<IAsyncDisposable>(new Gone(() => presence.Push(LivePresenceTests.Shown(Member, "offline", null))));
            },
            DoctorAsync = groups => DiagnoseAsync(fake, groups),
        }).RunAsync();
        Assert.True(voice.Closed);
        Assert.True(presence.Closed);
        return run;
    }

    /// <summary>The doctor itself, as the member bot.</summary>
    private static async Task<(int Code, string Text)> DiagnoseAsync(LiveMembersFake fake, string? groups)
    {
        var options = new ChordlyOptions();
        options.Tools.Groups = groups;
        var policy = Policies.From(options);
        using StringWriter output = new();
        var code = await new Doctor(fake.ByMember.CreateClient(policy), options, policy, new ToolFilter(options.Tools), output).RunAsync(TestContext.Current.CancellationToken);
        return (code, output.ToString());
    }

    private static async Task<T> ConnectAsync<T>(FakeGateway gateway, Func<Task<T>> connect)
    {
        var connecting = connect();
        await gateway.ConnectAsync();
        return await connecting;
    }

    private sealed class Gone(Action leave) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            leave();
            return default;
        }
    }
}
