using Chordly.Messages;
using ModelContextProtocol;

namespace Chordly.Tests.Messages;

/// <summary>Choosing where a message goes.</summary>
public class MessageRouteTests
{
    [Fact]
    public void A_webhook_url_is_refused_by_a_tool_that_does_not_accept_one()
        => Assert.Contains("not accepted by this tool", Assert.Throws<McpException>(() => MessageRoute.Parse(null, null, "https://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz")).Message, StringComparison.Ordinal);
}
