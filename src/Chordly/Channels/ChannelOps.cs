using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Channels;

/// <summary>
/// The create and edit steps every channel-like tool (text, voice, stage, forum, category) shares: check the category, send the
/// request, and build the body of a PATCH. Edits go out as raw JSON because NetCord's typed options omit null, and
/// removing a channel from its category needs <c>parent_id: null</c>.
/// </summary>
internal static class ChannelOps
{
    /// <summary>Creates a channel, first checking that its category (if any) exists in the server and really is a category.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="properties">What to create: name, type, parent category and the rest.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The channel Discord created.</returns>
    public static async Task<IGuildChannel> CreateAsync(RestClient rest, ulong guild, GuildChannelProperties properties, CancellationToken cancellationToken)
    {
        if (properties.ParentId is { } category)
        {
            await ChannelDescriptions.GetCategoryAsync(rest, guild, category, cancellationToken);
        }

        return await rest.CreateGuildChannelAsync(guild, properties, cancellationToken: cancellationToken);
    }

    /// <summary>The line every create tool returns, for example <c>Created text channel: general (ID: 1)</c>.</summary>
    /// <param name="label">What was created, for example "text channel".</param>
    /// <param name="channel">The channel that was created.</param>
    /// <returns>The one-line answer of a create tool.</returns>
    public static string CreatedLine(string label, IGuildChannel channel)
        => $"Created {label}: {channel.Name} (ID: {channel.Id.ToString(CultureInfo.InvariantCulture)})";

    /// <summary>Builds the body shared by the edit tools. Only the values that were given are written; an empty topic is written (it clears it).</summary>
    /// <param name="name">New name, or null to leave it.</param>
    /// <param name="topic">New topic (empty clears it), or null to leave it.</param>
    /// <param name="nsfw">New age-restriction flag, or null to leave it.</param>
    /// <param name="slowmode">New slow mode in seconds, or null to leave it.</param>
    /// <param name="position">New position, or null to leave it.</param>
    /// <returns>The JSON body for the edit request.</returns>
    public static JsonObject Patch(string? name = null, string? topic = null, bool? nsfw = null, int? slowmode = null, int? position = null)
    {
        JsonObject body = [];
        if (name is not null)
        {
            body["name"] = ToolArguments.RequireText(name, nameof(name)).Trim();
        }

        body.Set("topic", topic);

        body.Set("nsfw", nsfw);

        body.Set("rate_limit_per_user", slowmode);

        body.Set("position", position);

        return body;
    }

    /// <summary>
    /// Adds the category part of an edit: <see langword="null"/> leaves the channel where it is, an empty string removes it from its
    /// category, anything else moves it into that category (returned so the caller can check it exists).
    /// </summary>
    /// <param name="body">The edit body to add <c>parent_id</c> to.</param>
    /// <param name="categoryId">The category ID text; empty text moves the channel out of its category, null leaves it.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The parsed category ID, or null when none was given.</returns>
    public static ulong? ApplyCategory(JsonObject body, string? categoryId, string parameterName)
    {
        if (categoryId is null)
        {
            return null;
        }

        var parent = SnowflakeParser.Optional(categoryId, parameterName);
        body["parent_id"] = parent is { } id ? id.ToString(CultureInfo.InvariantCulture) : null;
        return parent;
    }

    /// <summary>
    /// Sends an edit. <paramref name="check"/> inspects the channel as it is now and throws if it is the wrong kind; the category
    /// is verified before anything is changed. Returns the channel before the change and the name Discord reports afterwards.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="channel">ID of the channel to edit.</param>
    /// <param name="parent">The category to verify first, or null.</param>
    /// <param name="body">The fields to change.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="check">Throws when the channel is the wrong kind, or null for no check.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The channel before the change and the name Discord reports afterwards.</returns>
    public static async Task<(IGuildChannel Existing, string Name)> PatchAsync(
        RestClient rest,
        ulong guild,
        ulong channel,
        ulong? parent,
        JsonObject body,
        string? reason,
        Action<IGuildChannel>? check,
        CancellationToken cancellationToken)
    {
        if (body.Count == 0)
        {
            throw new McpException("Nothing to change: provide at least one field to update.");
        }

        var existing = await ChannelDescriptions.GetInGuildAsync(rest, guild, channel, cancellationToken);
        check?.Invoke(existing);

        if (parent is { } category)
        {
            await ChannelDescriptions.GetCategoryAsync(rest, guild, category, cancellationToken);
        }

        var updated = await RawRest.PatchChannelAsync(rest, channel, body, ToolArguments.Reason(reason), cancellationToken);
        return (existing, (string?)updated?["name"] ?? existing.Name);
    }
}
