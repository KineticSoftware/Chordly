using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace Chordly.Webhooks;

/// <summary>
/// Parses a Discord webhook URL. Only Discord's own hosts are accepted so a tool call can never make the server contact
/// an arbitrary address, and the token is never included in anything the tools return except when a webhook is created.
/// </summary>
internal static partial class WebhookUrl
{
    private static readonly string[] s_hosts = ["discord.com", "discordapp.com", "canary.discord.com", "ptb.discord.com"];

    /// <summary>Matches the path of a Discord webhook address: its ID and token.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex(@"^/api(?:/v\d+)?/webhooks/(?<id>\d{15,20})/(?<token>[A-Za-z0-9_\-]{20,120})/?$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    /// <summary>Splits a webhook address into its ID and token, refusing any other host or path.</summary>
    /// <param name="url">The webhook address.</param>
    /// <returns>The webhook ID and token.</returns>
    public static (WebhookId Id, string Token) Parse(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new McpException("webhookUrl is required.");
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !s_hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)
            || Pattern().Match(uri.AbsolutePath) is not { Success: true } match
            || !ulong.TryParse(match.Groups["id"].ValueSpan, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
        {
            throw new McpException("webhookUrl must look like https://discord.com/api/webhooks/<id>/<token>.");
        }

        return (new WebhookId(id), match.Groups["token"].Value);
    }

    /// <summary>The webhook's address without its token.</summary>
    /// <param name="id">The webhook ID.</param>
    /// <returns>The address with the token replaced by a marker.</returns>
    public static string Masked(WebhookId id) => $"https://discord.com/api/webhooks/{id}/<token hidden>";

    /// <summary>Adds the same text as <see cref="Masked"/> to a builder, without making a string for it.</summary>
    /// <param name="sb">The builder.</param>
    /// <param name="id">ID of the webhook.</param>
    public static void AppendMasked(StringBuilder sb, WebhookId id) => sb.Append("https://discord.com/api/webhooks/").Append(id.Value).Append("/<token hidden>");
}
