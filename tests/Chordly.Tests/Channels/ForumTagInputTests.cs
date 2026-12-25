using Chordly.Channels;
using Chordly.Tests.Support;
using ModelContextProtocol;
using NetCord;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Channels;

/// <summary>Tag IDs given to a forum post or search.</summary>
public class ForumTagInputTests
{
    [Fact]
    public void Tag_ids_are_read_from_a_comma_separated_list()
    {
        Assert.Equal([1UL, 2UL], ForumTagInput.ParseIds(" 1, 2 "));
        Assert.Empty(ForumTagInput.ParseIds(""));
        Assert.StartsWith("tagIds", Assert.Throws<McpException>(() => ForumTagInput.ParseIds("1,x")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tag_the_forum_does_not_have_is_named()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ForumJson(ChannelId, "ideas"));
        var forum = (ForumGuildChannel)await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        Assert.Null(Record.Exception(() => ForumTagInput.RequireKnown(forum, [FakeDiscordHandler.BugTag])));
        var ex = Assert.Throws<McpException>(() => ForumTagInput.RequireKnown(forum, [FakeDiscordHandler.BugTag, 5]));
        Assert.Contains("Unknown tag ID(s) for forum ideas: 5.", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_tag_after_a_new_one_is_still_named()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}", FakeDiscordHandler.ForumJson(ChannelId, "ideas"));
        var forum = (ForumGuildChannel)await ChannelDescriptions.GetInGuildAsync(discord.CreateClient(), new(GuildId), new(ChannelId), CancellationToken.None);

        var ex = Assert.Throws<McpException>(() => ForumTagInput.Merge(forum, [new ForumTagInput { Name = "new" }, new ForumTagInput { Id = "5", Name = "gone" }]));

        Assert.Contains("Forum ideas has no tag 5.", ex.Message, StringComparison.Ordinal);
    }
}
