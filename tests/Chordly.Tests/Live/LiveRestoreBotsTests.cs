using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>The test bot is put back. LiveRestorePoolTests has more than one of them.</summary>
public class LiveRestoreBotsTests
{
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
}
