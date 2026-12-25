using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Access;

/// <summary>
/// Preview mode (R-117): reads go to Discord, and the first request that would change something is reported instead of sent.
/// Every tool sends through it, so one added later is covered too. It sits behind <see cref="GuardedRequestHandler"/>, so a
/// call the limits refuse is refused, not previewed.
/// </summary>
/// <param name="inner">Sends the requests that change nothing.</param>
internal sealed class PreviewRequestHandler(IRestRequestHandler inner) : IRestRequestHandler
{
    /// <summary>The longest body shown, in characters.</summary>
    internal const int MaxBodyLength = 4000;

    private const string Hidden = "<hidden>";

    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <inheritdoc />
    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        => request.Method == HttpMethod.Get || IsPrivate(request.Method, request.Address().PathAndQuery)
            ? inner.SendAsync(request, cancellationToken)
            : ReportAsync(request, cancellationToken);

    /// <inheritdoc />
    public void AddDefaultHeader(string name, IEnumerable<string> values) => inner.AddDefaultHeader(name, values);

    /// <inheritdoc />
    public void Dispose() => inner.Dispose();

    /// <summary>
    /// Whether a request that is not a read may still be sent, because nobody else sees what it does. A path the handler cannot
    /// read counts as a change.
    /// </summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="pathAndQuery">The address from its first slash.</param>
    /// <returns>True when it may be sent.</returns>
    private static bool IsPrivate(HttpMethod method, string pathAndQuery)
    {
        var path = pathAndQuery.AsSpan()[DiscordRoute.PathIn(pathAndQuery)];

        // Opening a direct message tells nobody, and reading one by user ID needs it.
        if (method == HttpMethod.Post)
        {
            return path is "users/@me/channels";
        }

        // The private reply to a slash command, which is how the person who ran it sees what happened. It is the only webhook
        // route with a token that the route table counts as the bot's own.
        return method == HttpMethod.Patch
            && path.StartsWith("webhooks/", StringComparison.Ordinal)
            && DiscordRoute.Classify(method, path).Target == RouteTarget.BotWide;
    }

    /// <summary>Answers a changing request with a description of it, and sends nothing.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Never returns a response.</returns>
    /// <exception cref="McpException">Always: the description.</exception>
    private static async Task<HttpResponseMessage> ReportAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content switch
        {
            null => null,
            MultipartContent parts => await FormAsync(parts, cancellationToken),
            var content => Masked(await content.ReadAsStringAsync(cancellationToken)),
        };

        var text = StringBuilders.Rent();
        text.Append("Preview mode (CHORDLY_PREVIEW): nothing was changed. Chordly would have sent:\n");
        text.Append(request.Method.Method).Append(' ');
        AppendRoute(text, request.Address().PathAndQuery);
        if (request.Headers.TryGetValues("X-Audit-Log-Reason", out var reasons))
        {
            foreach (var reason in reasons)
            {
                text.Append("\nAudit log reason: ").Append(Uri.UnescapeDataString(reason));
            }
        }

        if (!string.IsNullOrEmpty(body))
        {
            text.Append('\n').Append(body.AsSpan(0, Math.Min(body.Length, MaxBodyLength)));
            if (body.Length > MaxBodyLength)
            {
                text.Append(CultureInfo.InvariantCulture, $"... ({body.Length} characters in all)");
            }
        }

        text.Append("\nThe call stopped here. A tool that makes several changes shows only the first.");
        throw new McpException(StringBuilders.ToStringAndReturn(text));
    }

    /// <summary>Writes the path after the API version and the query, with a webhook's or interaction's token hidden.</summary>
    /// <param name="text">Where to write.</param>
    /// <param name="pathAndQuery">The address from its first slash.</param>
    private static void AppendRoute(StringBuilder text, string pathAndQuery)
    {
        var rest = pathAndQuery.AsSpan(DiscordRoute.PathIn(pathAndQuery).Start.GetOffset(pathAndQuery.Length));
        if (rest.StartsWith("webhooks/", StringComparison.Ordinal) || rest.StartsWith("interactions/", StringComparison.Ordinal))
        {
            // The segment after the ID is the token.
            var id = rest.IndexOf('/') + 1;
            var token = rest[id..].IndexOf('/');
            if (token >= 0)
            {
                var start = id + token + 1;
                var length = rest[start..].IndexOfAny('/', '?');
                text.Append(rest[..start]).Append(Hidden).Append(length < 0 ? [] : rest[(start + length)..]);
                return;
            }
        }

        text.Append(rest);
    }

    /// <summary>Describes a form with files: each field with its value, and a file that is not text by its name and size.</summary>
    /// <param name="parts">The form.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>One line for each field.</returns>
    private static async Task<string> FormAsync(MultipartContent parts, CancellationToken cancellationToken)
    {
        var lines = new StringBuilder();
        foreach (var part in parts)
        {
            var disposition = part.Headers.ContentDisposition;
            if (lines.Length > 0)
            {
                lines.Append('\n');
            }

            lines.Append(disposition?.Name?.Trim('"')).Append(": ");
            var type = part.Headers.ContentType?.MediaType;
            if (disposition?.FileName is { } file && type is not null && type != "application/json" && !type.StartsWith("text/", StringComparison.Ordinal))
            {
                lines.Append("file ").Append(file.Trim('"'));
                if (part.Headers.ContentLength is { } length)
                {
                    lines.Append(CultureInfo.InvariantCulture, $" ({length} bytes)");
                }
            }
            else
            {
                lines.Append(Masked(await part.ReadAsStringAsync(cancellationToken)));
            }
        }

        return lines.ToString();
    }

    /// <summary>A body ready to show: secrets hidden and embedded files described. Text that is not JSON is returned as it is.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The body to show.</returns>
    private static string Masked(string body)
    {
        if (body.Length == 0 || body[0] is not ('{' or '['))
        {
            return body;
        }

        try
        {
            var node = JsonNode.Parse(body);
            Mask(node);
            return node is null ? body : node.ToJsonString(Readable);
        }
        catch (JsonException)
        {
            return body;
        }
    }

    /// <summary>Hides, in place, every value whose name says it is a secret, and replaces embedded files with their length.</summary>
    /// <param name="node">The JSON.</param>
    private static void Mask(JsonNode? node)
    {
        if (node is JsonObject properties)
        {
            for (var i = 0; i < properties.Count; i++)
            {
                var (name, value) = properties.GetAt(i);
                if (name.Contains("token", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("password", StringComparison.OrdinalIgnoreCase))
                {
                    properties.SetAt(i, Hidden);
                }
                else if (Embedded(value) is { } summary)
                {
                    properties.SetAt(i, summary);
                }
                else
                {
                    Mask(value);
                }
            }
        }
        else if (node is JsonArray items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                Mask(items[i]);
            }
        }
    }

    /// <summary>What to show for a file written into the JSON as a <c>data:</c> address, such as a new avatar.</summary>
    /// <param name="value">A JSON value.</param>
    /// <returns>The description, or null when the value is not such a file.</returns>
    private static string? Embedded(JsonNode? value)
        => value is JsonValue scalar && scalar.TryGetValue(out string? text) && text.StartsWith("data:", StringComparison.Ordinal) && text.Contains(";base64,", StringComparison.Ordinal)
            ? string.Create(CultureInfo.InvariantCulture, $"<file, {text.Length} characters of base64>")
            : null;
}
