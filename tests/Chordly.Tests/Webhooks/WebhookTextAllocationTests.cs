using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Webhooks;

/// <summary>Allocation budget for the webhook list (R-071).</summary>
public class WebhookTextAllocationTests
{
    [Fact]
    public async Task A_list_of_webhooks_costs_little_more_than_the_text()
    {
        var json = "[" + string.Join(',', Enumerable.Range(1, 50).Select(i => FakeDiscordHandler.WebhookJson((ulong)i, 5, $"hook {i}"))) + "]";
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/guilds/{McpTestHelpers.GuildId}/webhooks", json);
        var webhooks = await discord.CreateClient().GetGuildWebhooksAsync(McpTestHelpers.GuildId, cancellationToken: TestContext.Current.CancellationToken);
        var list = webhooks.ToList();
        var text = Chordly.Webhooks.WebhookText.List(list);

        var bytes = AllocationMeter.PerCall(() => Chordly.Webhooks.WebhookText.List(list), 50);

        // Nothing is built besides the final string.
        Assert.True(bytes <= (text.Length * 2) + 1_000, $"WebhookText.List(50) allocated {bytes} bytes for {text.Length * 2} bytes of text");
    }
}
