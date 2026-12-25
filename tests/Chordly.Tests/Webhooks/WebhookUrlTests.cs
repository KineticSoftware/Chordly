using Chordly.Tests.Support;
using Chordly.Webhooks;
using ModelContextProtocol;

namespace Chordly.Tests.Webhooks;

/// <summary>Reading webhook URLs.</summary>
public class WebhookUrlTests
{
    private const ulong WebhookId = 900000000000000001;

    [Fact]
    public void A_webhook_url_is_required_where_one_is_needed()
        => Assert.Contains("webhookUrl is required", Assert.Throws<McpException>(() => WebhookUrl.Parse(null)).Message, StringComparison.Ordinal);

    [Fact]
    public void Webhook_url_parsing_accepts_the_versioned_and_canary_forms()
    {
        var (id, token) = WebhookUrl.Parse($"https://canary.discord.com/api/v10/webhooks/{WebhookId}/{FakeDiscordHandler.WebhookToken}");

        Assert.Equal(WebhookId, id.Value);
        Assert.Equal(FakeDiscordHandler.WebhookToken, token);
        Assert.DoesNotContain("token", WebhookUrl.Masked(id).Replace("<token hidden>", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
