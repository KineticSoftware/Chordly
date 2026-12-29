using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using NetCord.Rest;

namespace Chordly.Common;

/// <summary>
/// Raw JSON requests, for two cases. One is what NetCord's typed options cannot express: setting a field to an explicit
/// <c>null</c> (for example removing a channel from its category, ending a timeout, or clearing a nickname). The other is
/// long answers that would cost too much memory as objects. Everything else uses the typed client.
/// </summary>
internal static class RawRest
{
    /// <summary>Edits a channel with a raw body, so a field can be sent as an explicit <c>null</c>.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="channelId">ID of the channel.</param>
    /// <param name="body">The fields to change.</param>
    /// <param name="properties">Request properties such as the audit-log reason, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static Task<JsonNode?> PatchChannelAsync(
        RestClient rest, ChannelId channelId, JsonObject body, RestRequestProperties? properties, CancellationToken cancellationToken)
        => SendAsync(rest, HttpMethod.Patch, $"/channels/{channelId}", body, properties, cancellationToken);

    /// <summary>Modifies a guild member with a raw body, so a field can be sent as an explicit <c>null</c>.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="userId">ID of the member.</param>
    /// <param name="body">The fields to change.</param>
    /// <param name="properties">Request properties such as the audit-log reason, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static Task<JsonNode?> PatchMemberAsync(
        RestClient rest, GuildId guildId, UserId userId, JsonObject body, RestRequestProperties? properties, CancellationToken cancellationToken)
        => SendAsync(rest, HttpMethod.Patch, $"/guilds/{guildId}/members/{userId}", body, properties, cancellationToken);

    /// <summary>Sends a GET for a route NetCord has no method for and parses the JSON answer.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">The route, with its IDs as format arguments so NetCord can tell the rate-limit bucket.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="query">The query string with its leading ?, already escaped, or null. It is kept out of the route so the rate-limit bucket stays the same.</param>
    /// <returns>Discord's answer, or null when it has no body.</returns>
    public static async Task<JsonNode?> GetAsync(RestClient rest, FormattableString route, CancellationToken cancellationToken, string? query = null)
    {
        await using var response = await rest.SendRequestAsync(HttpMethod.Get, route, query, cancellationToken: cancellationToken);
        return await ParseAsync(response, cancellationToken);
    }

    /// <summary>Like <see cref="GetAsync"/>, for a large answer: it is read in place from pooled memory instead of becoming objects.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">The route, with its IDs as format arguments so NetCord can tell the rate-limit bucket.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="query">The query string with its leading ?, already escaped, or null.</param>
    /// <param name="resource">
    /// The server or channel the route is about, or null. Each one then has its own rate limit, and a route NetCord has a method for
    /// shares it with that method.
    /// </param>
    /// <param name="properties">How to send the request, such as what to do about a rate limit, or null for the usual way.</param>
    /// <returns>Discord's answer, for the caller to dispose, or null when it has no body.</returns>
    public static async Task<PooledJson?> GetPooledAsync(
        RestClient rest, FormattableString route, CancellationToken cancellationToken, string? query = null, TopLevelResourceInfo? resource = null,
        RestRequestProperties? properties = null)
    {
        await using var response = await rest.SendRequestAsync(HttpMethod.Get, route, query, resource, properties, cancellationToken: cancellationToken);
        return await PooledJson.ReadAsync(response, cancellationToken);
    }

    /// <summary>Like <see cref="GetPooledAsync"/>, for one of a server's lists. An answer with no body is an error.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">The list's route, with its IDs as format arguments.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="query">The query string with its leading ?, already escaped, or null.</param>
    /// <returns>Discord's answer, for the caller to dispose.</returns>
    /// <exception cref="JsonException">The answer has no body.</exception>
    public static Task<PooledJson> GetGuildListAsync(RestClient rest, FormattableString route, GuildId guild, CancellationToken cancellationToken, string? query = null)
        => GetListAsync(rest, route, new TopLevelResourceInfo(guild.Value), query, cancellationToken);

    /// <summary>Like <see cref="GetPooledAsync"/>, for one of a channel's lists. An answer with no body is an error.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">The list's route, with its IDs as format arguments.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="query">The query string with its leading ?, already escaped, or null.</param>
    /// <returns>Discord's answer, for the caller to dispose.</returns>
    /// <exception cref="JsonException">The answer has no body.</exception>
    public static Task<PooledJson> GetChannelListAsync(RestClient rest, FormattableString route, ChannelId channel, CancellationToken cancellationToken, string? query = null)
        => GetListAsync(rest, route, new TopLevelResourceInfo(channel.Value), query, cancellationToken);

    /// <summary>Sends a request with a JSON body through the REST client, so rate limits and error handling still apply.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="route">The route, with its IDs as format arguments so NetCord can tell the rate-limit bucket.</param>
    /// <param name="body">The JSON body.</param>
    /// <param name="properties">Request properties such as the audit-log reason, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer, or null when it has no body.</returns>
    public static async Task<JsonNode?> SendAsync(
        RestClient rest, HttpMethod method, FormattableString route, JsonObject body, RestRequestProperties? properties, CancellationToken cancellationToken)
    {
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        await using var response = await rest.SendRequestAsync(method, content, route, properties: properties, cancellationToken: cancellationToken);
        return await ParseAsync(response, cancellationToken);
    }

    /// <summary>Sends a request with no body, for a route NetCord has no method for, such as adding one user to an invite.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="method">The HTTP method.</param>
    /// <param name="route">The route, with its IDs as format arguments so NetCord can tell the rate-limit bucket.</param>
    /// <param name="properties">Request properties such as the audit-log reason, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when Discord has answered.</returns>
    public static async Task SendEmptyAsync(RestClient rest, HttpMethod method, FormattableString route, RestRequestProperties? properties, CancellationToken cancellationToken)
    {
        await using var response = await rest.SendRequestAsync(method, route, properties: properties, cancellationToken: cancellationToken);
    }

    /// <summary>Gets a list. No body is an error: read as an empty list, it would make a part look like the whole.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="route">The list's route, with its IDs as format arguments.</param>
    /// <param name="resource">The server or channel the list belongs to.</param>
    /// <param name="query">The query string with its leading ?, already escaped, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer, for the caller to dispose.</returns>
    /// <exception cref="JsonException">The answer has no body.</exception>
    private static async Task<PooledJson> GetListAsync(
        RestClient rest, FormattableString route, TopLevelResourceInfo resource, string? query, CancellationToken cancellationToken)
        => await GetPooledAsync(rest, route, cancellationToken, query, resource) ?? throw new JsonException("Discord sent an empty answer instead of a list.");

    /// <summary>Parses an answer's JSON; an answer with no body (204) gives null instead of an error.</summary>
    /// <param name="response">The answer's body.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The JSON, or null when there is none.</returns>
    private static async Task<JsonNode?> ParseAsync(Stream response, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await response.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length == 0)
        {
            return null;
        }

        buffer.Position = 0;
        return await JsonNode.ParseAsync(buffer, cancellationToken: cancellationToken);
    }
}
