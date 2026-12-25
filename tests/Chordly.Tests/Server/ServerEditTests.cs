using System.Text.Json.Nodes;
using Chordly.Server;

namespace Chordly.Tests.Server;

/// <summary>The body of an edit_server request, the names of what it changes and the answer.</summary>
public class ServerEditTests
{
    [Fact]
    public async Task Changes_are_named_in_the_order_they_were_set()
    {
        var edit = new ServerEdit();

        edit.SetProfile(" Name ", null);
        edit.SetModeration(null, "all_messages", null);
        edit.SetChannels(null, null, null, "555000000000000001", null, "  ");
        edit.SetDisplay(null, false);
        await edit.SetPicturesAsync(null, null, null, null, null, TestContext.Current.CancellationToken);
        edit.SetSystemChannelMessages(null);

        Assert.Equal(["name", "default notifications", "rules channel", "safety alerts channel", "boost progress bar"], edit.Changes);
        Assert.Equal("Name", edit.Body["name"]!.GetValue<string>());
        Assert.Equal("555000000000000001", edit.Body["rules_channel_id"]!.GetValue<string>());
        Assert.Null(edit.Body["safety_alerts_channel_id"]);
        Assert.False(edit.Body.ContainsKey("description"));
        Assert.False(edit.Body.ContainsKey("icon"));
    }

    [Fact]
    public async Task Only_a_picture_that_was_sent_and_not_kept_is_reported_as_ignored()
    {
        var png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52]);
        var edit = new ServerEdit();
        await edit.SetPicturesAsync(null, png, png, string.Empty, null, TestContext.Current.CancellationToken);

        var ignored = edit.IgnoredPictures(new JsonObject { ["splash"] = null, ["banner"] = "hash" });

        Assert.Equal(["invite splash (needs the invite splash perk, boost level 1)"], ignored);
        Assert.Empty(edit.IgnoredPictures(null));
    }

    [Fact]
    public void The_answer_names_the_server_when_known_and_says_what_was_not_applied()
    {
        Assert.Equal("Updated server (ID: 7): widget.", ServerEdit.Updated(null, new(7), ["widget"], null));
        Assert.Equal("Updated server **Den** (ID: 7): name, locale.", ServerEdit.Updated("Den", new(7), ["name", "locale"], []));
        Assert.Equal(
            "Updated server (ID: 7): server banner. Discord did not apply the a (needs x) or the b (needs y); the server probably lacks what it needs.",
            ServerEdit.Updated(null, new(7), ["server banner"], ["a (needs x)", "b (needs y)"]));
    }
}
