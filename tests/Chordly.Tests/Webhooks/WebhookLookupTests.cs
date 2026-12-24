using Chordly.Tests.Support;
using Chordly.Webhooks;
using ModelContextProtocol;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Webhooks;

/// <summary>Finding a webhook of a server.</summary>
public class WebhookLookupTests
{
    [Fact]
    public async Task A_webhook_of_the_server_is_found_and_another_servers_is_not()
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/webhooks/3", FakeDiscordHandler.WebhookJson(3, 5, "theirs", guildId: 7));
        var rest = discord.CreateClient();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal("theirs", (await WebhookLookup.FindAsync(rest, new(7), new(3), token)).Name);
        var refused = await Assert.ThrowsAsync<McpException>(() => WebhookLookup.FindAsync(rest, new(GuildId), new(3), token));

        Assert.Equal($"Webhook 3 was not found in server {GuildId}.", refused.Message);
    }
}
