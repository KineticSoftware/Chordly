namespace Chordly.Tests.Live;

/// <summary>What Chordly is started with when it runs as the member bot.</summary>
public class LiveRunMembersTests
{
    [Fact]
    public void The_member_bot_never_runs_with_the_test_bots_token()
    {
        var environment = LiveRun.EnvironmentForMember("1", "data", "member-token", ("CHORDLY_PRESENCE_STATUS", "idle"), ("CHORDLY_TOOL_GROUPS", null));

        Assert.Equal("member-token", environment["CHORDLY_DISCORD_TOKEN"]);
        Assert.Equal("idle", environment["CHORDLY_PRESENCE_STATUS"]);
        foreach (var taken in (string[])["CHORDLY_DISCORD_TOKEN_FILE", "Discord__Token", LiveAccounts.MemberVariable, LiveAccounts.BanVariable, "CHORDLY_TOOL_GROUPS"])
        {
            Assert.True(environment.TryGetValue(taken, out var value), taken);
            Assert.Null(value);
        }
    }
}
