using Chordly.Messages;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>One message in full.</summary>
public class MessageDetailsTests
{
    private static async Task<(FakeDiscordHandler Discord, RestClient Client, RestMessage Message)> ReplyAsync()
    {
        var reply = FakeDiscordHandler.MessageJson(7, ChannelId, "yes", type: 19, messageReference: $$"""{"message_id":"6","channel_id":"{{ChannelId}}"}""");
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", reply);
        var rest = discord.CreateClient();
        return (discord, rest, await rest.GetMessageAsync(ChannelId, 7, cancellationToken: CancellationToken.None));
    }

    [Fact]
    public async Task The_message_replied_to_is_looked_up_and_shown()
    {
        var (discord, rest, message) = await ReplyAsync();
        discord.On(HttpMethod.Get, $"/channels/{ChannelId}/messages/6", FakeDiscordHandler.MessageJson(6, ChannelId, "coming?"));

        var text = await MessageDetails.DescribeAsync(rest, message, new(ChannelId), CancellationToken.None);

        Assert.Contains("\n**Replying to:**\n", text, StringComparison.Ordinal);
        Assert.Contains("coming?", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ChannelId)]
    [InlineData(0UL)]
    public async Task A_reply_to_a_message_that_cannot_be_read_says_so(ulong channel)
    {
        var (discord, rest, message) = await ReplyAsync();

        var text = await MessageDetails.DescribeAsync(rest, message, new(channel), CancellationToken.None);

        Assert.EndsWith("\n**Replying to:** message 6 (deleted or not available)", text, StringComparison.Ordinal);
        Assert.Equal(channel == 0 ? 1 : 2, discord.Requests.Count);
    }

    [Fact]
    public async Task Attachments_are_listed_after_the_message()
    {
        const string attachments = """[{"id":"8","filename":"a.png","size":2048,"url":"https://cdn/a","proxy_url":"https://proxy/a"}]""";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", FakeDiscordHandler.MessageJson(7, ChannelId, "see", attachments: attachments));
        var rest = discord.CreateClient();
        var (message, channel) = await MessageDetails.FetchAsync(rest, MessageRoute.Parse(ChannelId.ToString(), null), new(7), null, CancellationToken.None);

        var text = await MessageDetails.DescribeAsync(rest, message, channel, CancellationToken.None);

        Assert.Equal(ChannelId, channel.Value);
        Assert.Contains("\n**Attachments:**\n- (Attachment ID: 8) `a.png` (", text, StringComparison.Ordinal);
        Assert.Contains(", unknown)\n  URL: https://cdn/a\n  Proxy URL: https://proxy/a", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_name_cannot_close_its_code_markup_in_the_list_of_attachments()
    {
        const string attachments = """[{"id":"8","filename":"a`\nb.png","size":1,"url":"https://cdn/a","proxy_url":"https://proxy/a"}]""";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", FakeDiscordHandler.MessageJson(7, ChannelId, "see", attachments: attachments));
        using var rest = discord.CreateClient();
        var message = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: TestContext.Current.CancellationToken);

        var text = await MessageDetails.DescribeAsync(rest, message, new(ChannelId), TestContext.Current.CancellationToken);

        Assert.Contains("\n**Attachments:**\n- (Attachment ID: 8) `a' b.png` (", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forward_shows_what_was_forwarded()
    {
        const string attachments = """[{"id":"8","filename":"a.png","size":2048,"url":"https://cdn/a"}]""";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", FakeDiscordHandler.ForwardJson(7, ChannelId, "from elsewhere", attachments));
        using var rest = discord.CreateClient();
        var message = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: TestContext.Current.CancellationToken);

        var text = await MessageDetails.DescribeAsync(rest, message, new(ChannelId), TestContext.Current.CancellationToken);

        Assert.Contains("Forwarded message (original author unknown): ```from elsewhere```\n  Attachments:\n    - (Attachment ID: 8) `a.png`", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Replying to", text, StringComparison.Ordinal);
        Assert.Single(discord.Requests);
    }

    [Fact]
    public async Task Embeds_are_whole_for_the_message_asked_for_and_cut_for_the_one_it_replies_to()
    {
        var long_ = new string('d', EmbedText.ListedText + 1);
        var embeds = $$"""[{"description":"{{long_}}"}]""";
        var original = FakeDiscordHandler.MessageJson(6, ChannelId, "asked", embeds: embeds);
        var reply = FakeDiscordHandler.MessageJson(
            7, ChannelId, "answered", type: 19, messageReference: $$"""{"message_id":"6","channel_id":"{{ChannelId}}"}""", referencedMessage: original, embeds: embeds);
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", reply);
        using var rest = discord.CreateClient();
        var message = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: TestContext.Current.CancellationToken);

        var text = await MessageDetails.DescribeAsync(rest, message, new(ChannelId), TestContext.Current.CancellationToken);

        var parts = text.Split("\n**Replying to:**\n");
        Assert.Contains($"Description: ```{long_}```", parts[0], StringComparison.Ordinal);
        Assert.DoesNotContain("…", parts[0], StringComparison.Ordinal);
        Assert.Contains($"Description: ```{long_[..^1]}```…", parts[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forwarded_embed_is_whole_for_the_message_asked_for()
    {
        var long_ = new string('d', EmbedText.ListedText + 1);
        var forward = FakeDiscordHandler.MessageJson(
            7, ChannelId, string.Empty, messageReference: """{"type":1,"message_id":"5","channel_id":"1"}""",
            extra: $$""","message_snapshots":[{"message":{"type":0,"content":"","attachments":[],"embeds":[{"description":"{{long_}}"}],"mentions":[]} }]""");
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", forward);
        using var rest = discord.CreateClient();
        var message = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: TestContext.Current.CancellationToken);

        var text = await MessageDetails.DescribeAsync(rest, message, new(ChannelId), TestContext.Current.CancellationToken);

        Assert.Contains($"Description: ```{long_}```", text, StringComparison.Ordinal);
    }
}
