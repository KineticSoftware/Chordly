using System.Net;
using Chordly.Messages;
using Chordly.Tests.Support;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>Deleting one message or many.</summary>
public class MessageDeletionTests
{
    private static readonly string Webhook = $"https://discord.com/api/webhooks/123456789012345678/{FakeDiscordHandler.WebhookToken}";

    private static readonly MessageRoute InChannel = MessageRoute.Parse("333333333333333333", null);

    [Fact]
    public void A_bulk_list_keeps_each_id_once_in_the_order_given()
        => Assert.Equal([3UL, 1UL], MessageDeletion.BulkIds(InChannel, ["3", "1", "3"]));

    [Fact]
    public void A_bad_bulk_list_is_refused()
    {
        var webhook = MessageRoute.Parse(null, null, Webhook, allowWebhook: true);

        Assert.Contains("one at a time", Assert.Throws<McpException>(() => MessageDeletion.BulkIds(webhook, ["1", "2"])).Message, StringComparison.Ordinal);
        Assert.Contains("2 to 100", Assert.Throws<McpException>(() => MessageDeletion.BulkIds(InChannel, ["1"])).Message, StringComparison.Ordinal);
        Assert.Contains("2 to 100", Assert.Throws<McpException>(() => MessageDeletion.BulkIds(InChannel, null)).Message, StringComparison.Ordinal);
        Assert.StartsWith("messageIds[1]", Assert.Throws<McpException>(() => MessageDeletion.BulkIds(InChannel, ["1", "x"])).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_webhooks_message_is_deleted_through_the_webhook()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Delete, $"/webhooks/123456789012345678/{FakeDiscordHandler.WebhookToken}/messages/7", "", HttpStatusCode.NoContent);

        await MessageDeletion.DeleteAsync(discord.CreateClient(), MessageRoute.Parse(null, null, Webhook, allowWebhook: true), new(7), new(9), CancellationToken.None);

        Assert.EndsWith("/messages/7?thread_id=9", Assert.Single(discord.Requests).PathAndQuery, StringComparison.Ordinal);
    }
}
