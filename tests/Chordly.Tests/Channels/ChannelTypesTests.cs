using Chordly.Channels;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Tests.Channels;

/// <summary>The words for a kind of channel.</summary>
public class ChannelTypesTests
{
    [Theory]
    [InlineData(" Text ", ChannelType.TextGuildChannel, "TEXT")]
    [InlineData("news", ChannelType.AnnouncementGuildChannel, "NEWS")]
    [InlineData("announcement", ChannelType.AnnouncementGuildChannel, "NEWS")]
    [InlineData("media", ChannelType.MediaForumGuildChannel, "MEDIA")]
    [InlineData("category", ChannelType.CategoryChannel, "CATEGORY")]
    public void A_word_names_a_type_and_its_filter_label(string word, ChannelType type, string label)
    {
        Assert.Equal(type, ChannelTypes.Parse(word));
        Assert.Equal(label, ChannelTypes.FilterLabel(word));
    }

    [Fact]
    public void Threads_can_be_filtered_for_but_not_created_here()
    {
        Assert.Equal("THREAD", ChannelTypes.FilterLabel("thread"));
        Assert.Throws<McpException>(() => ChannelTypes.Parse("thread"));
        Assert.Throws<McpException>(() => ChannelTypes.FilterLabel("nonsense"));
    }
}
