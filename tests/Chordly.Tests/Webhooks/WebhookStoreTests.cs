using Chordly.Images;
using Chordly.Tests.Support;
using Chordly.Webhooks;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tests.Webhooks;

/// <summary>Creating and editing webhooks.</summary>
public class WebhookStoreTests
{
    [Fact]
    public void A_name_is_checked_without_its_surrounding_spaces()
    {
        WebhookStore.CheckName(null);
        WebhookStore.CheckName("  " + new string('n', 80) + "  ");

        Assert.Throws<McpException>(() => WebhookStore.CheckName(new string('n', 81)));
        Assert.Throws<McpException>(() => WebhookStore.CheckName(" "));
    }

    [Fact]
    public async Task A_webhook_is_created_with_the_trimmed_name()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, "/channels/5/webhooks", FakeDiscordHandler.WebhookJson(3, 5, "alerts"));

        var created = await WebhookStore.CreateAsync(discord.CreateClient(), new(5), " alerts ", default, null, TestContext.Current.CancellationToken);

        Assert.Equal(FakeDiscordHandler.WebhookToken, created.Token);
        Assert.Contains("\"name\":\"alerts\"", Assert.Single(discord.Requests).Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_webhook_gets_the_picture_given_and_none_for_an_empty_one(bool hasPicture)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, "/channels/5/webhooks", FakeDiscordHandler.WebhookJson(3, 5, "alerts"));
        var picture = new Picture(true, new ImageProperties(ImageFormat.Png, hasPicture ? new byte[] { 1, 2, 3 } : []));

        await WebhookStore.CreateAsync(discord.CreateClient(), new(5), "alerts", picture, null, TestContext.Current.CancellationToken);

        var body = Assert.Single(discord.Requests).Body!;
        Assert.Equal(hasPicture, body.Contains("\"avatar\":\"data:image/png;base64,AQID\"", StringComparison.Ordinal));
        Assert.Equal(hasPicture, body.Contains("base64", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_what_was_given_is_changed()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, "/webhooks/3", FakeDiscordHandler.WebhookJson(3, 6, "renamed"));

        var updated = await WebhookStore.ModifyAsync(discord.CreateClient(), new(3), " renamed ", new(6), default, null, TestContext.Current.CancellationToken);

        Assert.Equal("renamed", updated.Name);
        Assert.Equal("""{"name":"renamed","channel_id":6}""", Assert.Single(discord.Requests).Body);
    }
}
