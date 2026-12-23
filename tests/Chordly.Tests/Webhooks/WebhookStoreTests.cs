using Chordly.Tests.Support;
using Chordly.Webhooks;
using ModelContextProtocol;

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

        var created = await WebhookStore.CreateAsync(discord.CreateClient(), 5, " alerts ", default, null, TestContext.Current.CancellationToken);

        Assert.Equal(FakeDiscordHandler.WebhookToken, created.Token);
        Assert.Contains("\"name\":\"alerts\"", Assert.Single(discord.Requests).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_what_was_given_is_changed()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Patch, "/webhooks/3", FakeDiscordHandler.WebhookJson(3, 6, "renamed"));

        var updated = await WebhookStore.ModifyAsync(discord.CreateClient(), 3, " renamed ", 6, default, null, TestContext.Current.CancellationToken);

        Assert.Equal("renamed", updated.Name);
        Assert.Equal("""{"name":"renamed","channel_id":6}""", Assert.Single(discord.Requests).Body);
    }
}
