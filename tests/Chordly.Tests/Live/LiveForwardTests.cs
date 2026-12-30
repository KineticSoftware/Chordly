using NetCord;

namespace Chordly.Tests.Live;

/// <summary>The part of the live run's forwarded message that needs no Discord.</summary>
public class LiveForwardTests
{
    [Fact]
    public void A_forward_only_refers_to_the_message()
    {
        var forward = LiveForward.ForwardOf(1, 2);

        Assert.Equal(MessageReferenceType.Forward, forward.MessageReference!.Type);
        Assert.Equal(1UL, forward.MessageReference.ChannelId);
        Assert.Equal(2UL, forward.MessageReference.MessageId);
        Assert.Null(forward.Content);
        Assert.Null(forward.Embeds);
        Assert.Null(forward.Attachments);
    }

    [Fact]
    public void The_forwarded_message_has_text_an_embed_and_a_file()
    {
        using var file = new MemoryStream();

        var source = LiveForward.Source(file);

        Assert.Equal(LiveForward.Text, source.Content);
        Assert.Equal(LiveForward.Title, Assert.Single(source.Embeds!).Title);
        Assert.Equal(LiveForward.FileName, Assert.Single(source.Attachments!).FileName);
    }
}
