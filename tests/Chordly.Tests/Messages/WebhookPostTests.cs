using Chordly.Messages;
using ModelContextProtocol;

namespace Chordly.Tests.Messages;

/// <summary>Messages posted through webhooks.</summary>
public class WebhookPostTests
{
    [Fact]
    public void Blank_extras_are_left_out_and_only_users_can_be_pinged()
    {
        var post = WebhookPost.Read("hi @everyone", null, null, " ", null, null, true, null, " ", []);

        Assert.Equal("hi @everyone", post.Content);
        Assert.Null(post.Username);
        Assert.Null(post.ThreadName);
        Assert.Null(post.AppliedTags);
        Assert.NotNull(post.AllowedMentions);
        Assert.False(post.AllowedMentions.Everyone);
        Assert.Empty(post.AllowedMentions.AllowedRoles!);
        Assert.Null(post.AllowedMentions.AllowedUsers);
    }

    [Fact]
    public void A_new_forum_post_carries_its_title_and_tags()
    {
        var post = WebhookPost.Read(null, new EmbedInput { Title = "t" }, null, " Bot ", null, null, null, null, " Post ", [1]);

        Assert.Null(post.Content);
        Assert.Equal("Bot", post.Username);
        Assert.Equal("Post", post.ThreadName);
        Assert.Equal([1ul], post.AppliedTags!);
    }

    [Theory]
    [InlineData(null, null, null, null, 0)]
    [InlineData("hi", 81, null, null, 0)]
    [InlineData("hi", null, 5ul, "post", 0)]
    [InlineData("hi", null, null, null, 1)]
    public void Wrong_combinations_are_refused(string? message, int? nameLength, ulong? thread, string? threadName, int tagCount)
        => Assert.Throws<McpException>(() => WebhookPost.Read(
            message, null, null, nameLength is { } length ? new string('u', length) : null, null, null, null, thread is { } id ? new(id) : null, threadName, new ulong[tagCount]));
}
