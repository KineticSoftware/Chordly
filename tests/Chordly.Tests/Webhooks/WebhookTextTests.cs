using Chordly.Tests.Support;
using Chordly.Webhooks;
using NetCord.Rest;

namespace Chordly.Tests.Webhooks;

/// <summary>How webhooks are written.</summary>
public class WebhookTextTests
{
    private static async Task<Webhook> WebhookAsync(string json)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/webhooks/3", json);
        return await discord.CreateClient().GetWebhookAsync(3, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_list_never_shows_a_token()
    {
        var webhook = await WebhookAsync(FakeDiscordHandler.WebhookJson(3, 5, "alerts"));

        Assert.Equal("**Retrieved 1 webhooks:**\n- (ID: 3) **[alerts]** https://discord.com/api/webhooks/3/<token hidden> | Channel: 5", WebhookText.List([webhook]));
        Assert.Equal("No webhooks found", WebhookText.List([]));
        Assert.Equal("Updated alerts webhook (ID: 3): https://discord.com/api/webhooks/3/<token hidden>", WebhookText.Updated(webhook));
    }

    [Fact]
    public async Task A_new_webhook_shows_its_token_once()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Post, "/channels/5/webhooks", FakeDiscordHandler.WebhookJson(3, 5, "alerts"));
        var created = await discord.CreateClient().CreateWebhookAsync(5, new WebhookProperties("alerts"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal($"Created alerts webhook (ID: 3): https://discord.com/api/webhooks/3/{FakeDiscordHandler.WebhookToken}", WebhookText.Created(created));
    }

    [Fact]
    public async Task A_posted_message_is_named_when_discord_returns_it()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/channels/5/messages/9", FakeDiscordHandler.MessageJson(9, 5, "hi"));
        var sent = await discord.CreateClient().GetMessageAsync(5, 9, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Message sent successfully. Message ID: 9 in channel 5", WebhookText.Sent(sent));
        Assert.Equal("Message sent successfully.", WebhookText.Sent(null));
    }
}
