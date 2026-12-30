using Chordly.Channels;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Tests.Channels;

/// <summary>The arguments of create_thread.</summary>
public class NewThreadTests
{
    private static NewThread Read(
        string name = "t", string? content = null, string? messageId = null, int? slowmode = null, int? archive = null, string? tagIds = null, string? visibility = null)
        => NewThread.Read(name, content, messageId, slowmode, archive, tagIds, visibility, invitable: null);

    [Fact]
    public void The_title_is_trimmed_and_a_thread_is_public_unless_said()
    {
        var thread = Read(name: "  Plans  ", archive: 10080, tagIds: "1,2");

        Assert.Equal("Plans", thread.Title);
        Assert.Equal(ChannelType.PublicGuildThread, thread.Kind);
        Assert.Equal(ThreadArchiveDuration.OneWeek, thread.Archive);
        Assert.Equal([1UL, 2UL], thread.Tags!);
        Assert.Equal(ChannelType.PrivateGuildThread, Read(visibility: " Private ").Kind);
    }

    [Fact]
    public void The_first_bad_argument_is_the_one_reported()
    {
        Assert.StartsWith("messageId", Assert.Throws<McpException>(() => Read(messageId: "x", slowmode: -1)).Message, StringComparison.Ordinal);
        Assert.StartsWith("slowmode", Assert.Throws<McpException>(() => Read(slowmode: -1, archive: 5)).Message, StringComparison.Ordinal);
        Assert.StartsWith("autoArchiveMinutes", Assert.Throws<McpException>(() => Read(archive: 5, visibility: "x")).Message, StringComparison.Ordinal);
        Assert.StartsWith("visibility", Assert.Throws<McpException>(() => Read(visibility: "x")).Message, StringComparison.Ordinal);
        Assert.Contains("always public", Assert.Throws<McpException>(() => Read(messageId: "777", visibility: "private")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_title_or_message_that_is_too_long_is_refused()
    {
        Assert.Contains("at most 100", Assert.Throws<McpException>(() => Read(name: new string('n', 101))).Message, StringComparison.Ordinal);
        Assert.Throws<McpException>(() => Read(content: new string('c', 2001)));
    }
}
