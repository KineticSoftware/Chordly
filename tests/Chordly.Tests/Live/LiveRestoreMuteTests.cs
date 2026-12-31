namespace Chordly.Tests.Live;

/// <summary>A server mute or deafen that the live test left is lifted.</summary>
public class LiveRestoreMuteTests
{
    private static readonly (string, string?) s_member = ("CHORDLY_LIVE_MEMBER_TOKEN", LiveRestoreFake.TokenOf(LiveRestoreFake.Member));

    private static readonly (string, string?) s_target = ("CHORDLY_LIVE_BAN_USER_ID", LiveRestoreFake.Text(LiveRestoreFake.Target));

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
}
