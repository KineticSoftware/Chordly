using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>A failure of the restore whose message is safe for a public log: it holds no ID, name or token.</summary>
/// <param name="message">What went wrong.</param>
/// <param name="namesBot">Whether the message says which test bot it is about.</param>
internal sealed class LiveRestoreException(string message, bool namesBot = false) : Exception(message)
{
    /// <summary>Whether the message says which test bot it is about.</summary>
    public bool NamesBot => namesBot;
}

/// <summary>
/// What the restore asks of Discord. No request waits longer than a set time, so that neither a rate limit nor a silent server can
/// hang the run. The run's own cancellation is not passed on: a restore that is under way is left to finish.
/// </summary>
/// <param name="rest">The test bot's client.</param>
/// <param name="pictures">Fetches pictures from Discord's CDN.</param>
/// <param name="patience">How long one request may take.</param>
internal sealed class LiveRestoreDiscord(RestClient rest, HttpClient pictures, TimeSpan patience)
{
    /// <summary>Reads something.</summary>
    /// <param name="route">The route.</param>
    /// <returns>Discord's answer, or null when it has no body.</returns>
    public async Task<JsonNode?> GetAsync(FormattableString route)
    {
        using var limit = new CancellationTokenSource(patience);
        return await RawRest.GetAsync(rest, route, limit.Token);
    }

    /// <summary>Reads something that must be an object.</summary>
    /// <param name="route">The route.</param>
    /// <returns>The object.</returns>
    public async Task<JsonObject> ObjectAsync(FormattableString route)
        => await GetAsync(route) as JsonObject ?? throw new LiveRestoreException("Discord sent no object.");

    /// <summary>Reads something that must be a list.</summary>
    /// <param name="route">The route.</param>
    /// <returns>The list's objects.</returns>
    public async Task<IReadOnlyList<JsonObject>> ListAsync(FormattableString route)
        => await GetAsync(route) is JsonArray list ? [.. list.OfType<JsonObject>()] : throw new LiveRestoreException("Discord sent no list.");

    /// <summary>Reads something that may not be there.</summary>
    /// <param name="route">The route.</param>
    /// <returns>The object, or null when Discord answers that there is none.</returns>
    public async Task<JsonObject?> FindAsync(FormattableString route)
    {
        try
        {
            return await GetAsync(route) as JsonObject;
        }
        catch (RestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>Changes something.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="route">The route.</param>
    /// <param name="body">What to send.</param>
    /// <returns>Discord's answer, or null when it has no body.</returns>
    public async Task<JsonNode?> SendAsync(HttpMethod method, FormattableString route, JsonObject body)
    {
        using var limit = new CancellationTokenSource(patience);
        return await RawRest.SendAsync(rest, method, route, body, properties: null, limit.Token);
    }

    /// <summary>Deletes something.</summary>
    /// <param name="route">The route.</param>
    /// <returns>A task that finishes when Discord has answered.</returns>
    public async Task DeleteAsync(FormattableString route)
    {
        using var limit = new CancellationTokenSource(patience);
        await RawRest.SendEmptyAsync(rest, HttpMethod.Delete, route, properties: null, limit.Token);
    }

    /// <summary>Fetches the server's icon as Discord keeps it.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="hash">The icon's hash.</param>
    /// <returns>The file.</returns>
    public async Task<byte[]> IconAsync(ulong guild, string hash)
    {
        using var limit = new CancellationTokenSource(patience);
        var extension = hash.StartsWith("a_", StringComparison.Ordinal) ? "gif" : "png";
        var address = string.Create(CultureInfo.InvariantCulture, $"https://cdn.discordapp.com/icons/{guild}/{hash}.{extension}?size=4096");
        return await pictures.GetByteArrayAsync(new Uri(address), limit.Token);
    }

    /// <summary>
    /// What may be said about a failure in a public log. Discord's own words and an exception's message can name things, so only
    /// numbers and the kind of failure are given.
    /// </summary>
    /// <param name="e">The failure.</param>
    /// <returns>The description.</returns>
    public static string Describe(Exception e)
    {
        if (e is LiveRestoreException)
        {
            return e.Message;
        }

        if (e is not RestException refused)
        {
            return e is OperationCanceledException ? "no answer in time" : e.GetType().Name;
        }

        var text = new StringBuilder("HTTP ").Append((int)refused.StatusCode);
        return refused.Error is { } error ? text.Append(", Discord error ").Append(error.Code).ToString() : text.ToString();
    }
}
