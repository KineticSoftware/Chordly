using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>What the live test made is removed, and nothing else.</summary>
public class LiveRestoreSweepTests
{
    /// <summary>One of each kind under the test's name goes; a look-alike of each stays.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Every_kind_is_removed_and_look_alikes_stay()
    {
        var fake = new LiveRestoreFake();
        var server = $"/guilds/{LiveRestoreFake.Guild}";
        (string Path, string Key)[] kinds =
        [
            (server + "/channels", "id"), (server + "/roles", "id"), (server + "/scheduled-events", "id"), (server + "/auto-moderation/rules", "id"),
            (server + "/templates", "code"), (server + "/emojis", "id"), (server + "/stickers", "id"), (server + "/soundboard-sounds", "sound_id"),
            ($"/applications/{LiveRestoreFake.Bot}/emojis", "id"),
        ];
        var next = 0;
        foreach (var (path, key) in kinds)
        {
            foreach (var name in (string[])["chordly-live-thing", "chordly_live", "chordly-livestream", "my chordly-live", "Chordly fixture event", "live-fixtures"])
            {
                fake.Lists[path].Add((JsonNode)new JsonObject { [key] = $"item{++next}", ["name"] = name });
            }
        }

        var result = await fake.RunAsync();

        Assert.Empty(result.Left);
        Assert.Equal(2 * kinds.Length, fake.Writes.Count);
        Assert.Equal(9, result.Changed.Count);
        foreach (var (path, _) in kinds)
        {
            var left = fake.Lists[path].Select(item => (string?)item!["name"]).Except(["general", "rules", "lounge"]);
            Assert.Equal(["chordly-livestream", "my chordly-live", "Chordly fixture event", "live-fixtures"], left);
        }
    }

    /// <summary>Categories go last, and a role of an integration stays.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Categories_go_last_and_managed_roles_stay()
    {
        var fake = new LiveRestoreFake();
        var server = $"/guilds/{LiveRestoreFake.Guild}";
        fake.Lists[server + "/channels"].Add((JsonNode)LiveRestoreFake.Channel("11", "chordly-live-category", 4));
        fake.Lists[server + "/channels"].Add((JsonNode)LiveRestoreFake.Channel("12", "chordly-live-text"));
        fake.Lists[server + "/roles"].Add((JsonNode)new JsonObject { ["id"] = "13", ["name"] = "chordly-live", ["managed"] = true });

        await fake.RunAsync();

        Assert.Equal(["DELETE /channels/12", "DELETE /channels/11"], fake.Writes);
    }

    /// <summary>The names the live test gives are told from names that only look like them.</summary>
    /// <param name="name">A name.</param>
    /// <param name="ours">Whether it is the test's.</param>
    [Theory]
    [InlineData("chordly-live", true)]
    [InlineData("chordly_live", true)]
    [InlineData("chordly-live-category", true)]
    [InlineData("chordly_live_2", true)]
    [InlineData("chordly-live Zoë 日本", true)]
    [InlineData("chordly-lives", false)]
    [InlineData("chordly-livestream", false)]
    [InlineData("chordly_live2", false)]
    [InlineData("Chordly-live", false)]
    [InlineData("chordlylivenonsense", false)]
    [InlineData("not-chordly-live", false)]
    [InlineData(" chordly-live", false)]
    [InlineData("chordly", false)]
    [InlineData(null, false)]
    public void Only_the_tests_own_names_match(string? name, bool ours)
        => Assert.Equal(ours, LiveRestoreSweep.IsTestName(name));
}
