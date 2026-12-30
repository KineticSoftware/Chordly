using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>The bots are put back.</summary>
public class LiveRestoreBotsTests
{
    private static readonly string s_server = $"/guilds/{LiveRestoreFake.Guild}";

    private static readonly (string, string?) s_member = ("CHORDLY_LIVE_MEMBER_TOKEN", LiveRestoreFake.TokenOf(LiveRestoreFake.Member));

    private static readonly (string, string?) s_target = ("CHORDLY_LIVE_BAN_USER_ID", LiveRestoreFake.Text(LiveRestoreFake.Target));

    /// <summary>Server Members and Message Content come on and Presence goes off.</summary>
    /// <param name="flags">The application's flags.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData((1 << 13) | (1 << 15) | (1 << 19))]
    [InlineData((1 << 15) | 1)]
    public async Task The_intents_are_set(int flags)
    {
        var fake = new LiveRestoreFake();
        fake.Application["flags"] = flags;

        var result = await fake.RunAsync();

        Assert.Empty(result.Left);
        Assert.Equal(["PATCH /applications/@me"], fake.Writes);
        Assert.Equal((1 << 15) | (1 << 19), (int?)fake.Application["flags"]);
    }

    /// <summary>A nickname, bio and pictures the test left on the bot are taken off.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_bots_profile_is_put_back()
    {
        var fake = new LiveRestoreFake();
        var me = fake.Members[LiveRestoreFake.Bot];
        me["nick"] = "chordly-live-kept";
        me["avatar"] = "a";
        me["banner"] = "b";

        var result = await fake.RunAsync();

        Assert.Empty(result.Left);
        Assert.Null(me["nick"]);
        Assert.Null(me["avatar"]);
        Assert.Null(me["banner"]);
        Assert.Equal(string.Empty, (string?)me["bio"]);
    }

    /// <summary>A given nickname is put back; without one, a nickname that is not the test's stays.</summary>
    /// <param name="wanted">The variable's value.</param>
    /// <param name="after">The nickname afterwards.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("Testy", "Testy")]
    [InlineData(null, "Someone's choice")]
    [InlineData("none", null)]
    public async Task The_nickname_follows_the_variable(string? wanted, string? after)
    {
        var fake = new LiveRestoreFake();
        fake.Members[LiveRestoreFake.Bot]["nick"] = "Someone's choice";

        await fake.RunAsync(("BOT_NICKNAME", wanted));

        Assert.Equal(after, (string?)fake.Members[LiveRestoreFake.Bot]["nick"]);
        Assert.Null(fake.Members[LiveRestoreFake.Bot]["bio"]);
    }

    /// <summary>The /botname command goes, and another command stays.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_botname_command_is_removed()
    {
        var fake = new LiveRestoreFake();
        var commands = fake.Lists[$"/applications/{LiveRestoreFake.Bot}/commands"];
        commands.Add((JsonNode)new JsonObject { ["id"] = "21", ["name"] = "botname" });
        commands.Add((JsonNode)new JsonObject { ["id"] = "22", ["name"] = "other" });

        await fake.RunAsync();

        Assert.Equal([$"DELETE /applications/{LiveRestoreFake.Bot}/commands/21"], fake.Writes);
    }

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

    /// <summary>A server mute or deafen on the bot or the member bot is lifted.</summary>
    /// <param name="isTheTestBot">Which of the two has it.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_mute_is_lifted(bool isTheTestBot)
    {
        var fake = new LiveRestoreFake();
        var muted = fake.Members[isTheTestBot ? LiveRestoreFake.Bot : LiveRestoreFake.Member];
        muted["deaf"] = true;

        var result = await fake.RunAsync(s_member, s_target);

        Assert.Equal([isTheTestBot ? "the bot's server mute or deafen" : "the member bot's server mute or deafen"], result.Changed);
        Assert.False((bool?)muted["deaf"]);
        Assert.False((bool?)muted["mute"]);
    }

    /// <summary>A mute that Discord lifts only in voice is a warning, not a failure that would hold up every run after it.</summary>
    /// <param name="isTheTestBot">Which of the two has it.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_mute_outside_voice_is_a_warning(bool isTheTestBot)
    {
        var fake = new LiveRestoreFake();
        fake.Members[isTheTestBot ? LiveRestoreFake.Bot : LiveRestoreFake.Member]["mute"] = true;
        fake.Refuse = request => request.Method == HttpMethod.Patch ? 40032 : null;

        var result = await fake.RunAsync(s_member, s_target);

        Assert.Empty(result.Left);
        Assert.Empty(result.Changed);
        Assert.Contains("still server muted", Assert.Single(result.Warnings), StringComparison.Ordinal);
        Assert.Single(fake.Writes);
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

    /// <summary>The ID is the first part of a bot token.</summary>
    [Fact]
    public void The_id_is_read_from_a_token()
    {
        Assert.Equal(LiveRestoreFake.Member, LiveRestoreBots.IdOf(LiveRestoreFake.TokenOf(LiveRestoreFake.Member)));
        Assert.Null(LiveRestoreBots.IdOf(null));
        Assert.Null(LiveRestoreBots.IdOf("a.b"));
        Assert.Null(LiveRestoreBots.IdOf("!!.b.c"));
        Assert.Null(LiveRestoreBots.IdOf("aGVsbG8.b.c"));
    }
}
