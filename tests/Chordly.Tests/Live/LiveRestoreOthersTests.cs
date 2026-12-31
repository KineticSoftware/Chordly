using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>The member bot and the ban target are put back.</summary>
public class LiveRestoreOthersTests
{
    private static readonly string s_server = $"/guilds/{LiveRestoreFake.Guild}";

    private static readonly (string, string?) s_member = ("CHORDLY_LIVE_MEMBER_TOKEN", LiveRestoreFake.TokenOf(LiveRestoreFake.Member));

    private static readonly (string, string?) s_target = ("CHORDLY_LIVE_BAN_USER_ID", LiveRestoreFake.Text(LiveRestoreFake.Target));

    /// <summary>The member bot loses the test's nickname and roles, its timeout, mute and verification bypass, and keeps the rest.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_member_bot_is_put_back()
    {
        var fake = new LiveRestoreFake();
        fake.Lists[s_server + "/roles"].Add((JsonNode)new JsonObject { ["id"] = "31", ["name"] = "Member" });
        fake.Lists[s_server + "/roles"].Add((JsonNode)new JsonObject { ["id"] = "32", ["name"] = "chordly-live-members-low" });
        var member = fake.Members[LiveRestoreFake.Member];
        member["nick"] = "chordly-live Zoë 日本";
        member["communication_disabled_until"] = DateTimeOffset.UtcNow.AddMinutes(5).ToString("o");
        member["flags"] = 4 | 1;
        member["mute"] = true;
        member["roles"] = new JsonArray("31", "32");

        var result = await fake.RunAsync(s_member);

        Assert.Empty(result.Left);
        Assert.Null(member["nick"]);
        Assert.Null(member["communication_disabled_until"]);
        Assert.Equal(1, (int?)member["flags"]);
        Assert.False((bool?)member["mute"]);
        Assert.Equal(["31"], member["roles"]!.AsArray().Select(role => (string?)role));
        Assert.DoesNotContain(fake.Writes, write => write.Contains("/bans/", StringComparison.Ordinal) || write == $"DELETE {s_server}/members/{LiveRestoreFake.Member}");
    }

    /// <summary>A member bot that is not in the server is a warning.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_missing_member_bot_is_a_warning()
    {
        var fake = new LiveRestoreFake();
        fake.Members.Remove(LiveRestoreFake.Member);

        var result = await fake.RunAsync(s_member, s_target);

        Assert.Empty(result.Left);
        Assert.Contains("is not in the server", Assert.Single(result.Warnings), StringComparison.Ordinal);
    }

    /// <summary>A part that is left out because its variable is not set is said to be.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_bots_that_are_not_named_are_said_to_be_left_out()
    {
        var fake = new LiveRestoreFake();

        var result = await fake.RunAsync();

        Assert.Equal(2, result.Warnings.Count);
        Assert.Contains("::warning::CHORDLY_LIVE_MEMBER_TOKEN is not set", result.Report(), StringComparison.Ordinal);
        Assert.Contains("::warning::CHORDLY_LIVE_BAN_USER_ID is not set", result.Report(), StringComparison.Ordinal);
    }

    /// <summary>The ban of the ban target is lifted, but only when it is a bot.</summary>
    /// <param name="isBot">Whether the banned account is a bot.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_banned_bot_is_unbanned(bool isBot)
    {
        var fake = new LiveRestoreFake();
        fake.Bans[LiveRestoreFake.Target] = new JsonObject { ["user"] = new JsonObject { ["bot"] = isBot } };

        var result = await fake.RunAsync(s_member, s_target);

        Assert.Empty(result.Left);
        Assert.Equal(isBot, !fake.Bans.ContainsKey(LiveRestoreFake.Target));
        Assert.Equal(isBot ? 0 : 1, result.Warnings.Count);
    }

    /// <summary>When two of the three bots are one account, neither of the other two is touched.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_same_account_twice_is_left_alone()
    {
        var fake = new LiveRestoreFake();
        // Only the look at the member bot would lift a timeout.
        fake.Members[LiveRestoreFake.Bot]["communication_disabled_until"] = DateTimeOffset.UtcNow.AddMinutes(5).ToString("o");

        var result = await fake.RunAsync(("CHORDLY_LIVE_MEMBER_TOKEN", LiveRestoreFake.TokenOf(LiveRestoreFake.Bot)), s_target);

        Assert.Empty(fake.Writes);
        Assert.Single(result.Warnings);
    }
}
