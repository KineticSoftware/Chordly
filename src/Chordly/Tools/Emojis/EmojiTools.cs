using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Emojis;
using Chordly.Identity;
using Chordly.Images;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Emojis;

/// <summary>Custom emojis and stickers: the server's, the bot application's own emojis, and Discord's standard sticker packs.</summary>
[McpServerToolType]
[ToolGroup("Emojis")]
public sealed partial class EmojiTools(RestClient rest, GuildResolver guilds, BotUser bot)
{
    // ---- read ----

    /// <summary>
    /// List or show custom emojis and stickers. kind is emoji (default) or sticker. scope is server (default), application (the bot
    /// application's own emojis, usable in any server) or standard (Discord's own sticker packs). Give id to show one. With scope
    /// standard (kind sticker) no id lists Discord's sticker packs with their stickers, and an id shows one standard sticker. kind sound
    /// lists the soundboard sounds of the server, or with scope standard Discord's default sounds
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured; not needed for scope application or standard)</param>
    /// <param name="kind">emoji, sticker or sound (default emoji)</param>
    /// <param name="scope">server, application or standard (default server)</param>
    /// <param name="id">ID of one emoji, sticker or sound to show</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_expressions", Title = "Get emojis and stickers", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(When = "No permission; every member can see the server's emojis and stickers")]
    [Description("List or show custom emojis and stickers. kind is emoji (default) or sticker. scope is server (default), application (the bot application's own emojis, usable in any server) or standard (Discord's own sticker packs). " +
        "Give id to show one. With scope standard (kind sticker) no id lists Discord's sticker packs with their stickers, and an id shows one standard sticker. " +
        "kind sound lists the soundboard sounds of the server, or with scope standard Discord's default sounds")]
    public async Task<string> GetExpressions(
        [Description("Discord server ID (optional if a default server is configured; not needed for scope application or standard)")] string? guildId = null,
        [Description("emoji, sticker or sound (default emoji)")] string? kind = null,
        [Description("server, application or standard (default server)")] string? scope = null,
        [Description("ID of one emoji, sticker or sound to show")] string? id = null,
        CancellationToken cancellationToken = default)
    {
        var (what, where) = ExpressionRules.ReadKind(kind, scope);
        var one = SnowflakeParser.Optional(id, nameof(id));
        if (what == "sound")
        {
            return await GetSoundsAsync(where, guildId, one is { } soundNumber ? new SoundId(soundNumber) : null, cancellationToken);
        }

        if (where == "standard")
        {
            if (what != "sticker")
            {
                throw new McpException("Discord's standard packs only hold stickers: use kind sticker with scope standard.");
            }

            if (one is { } stickerId)
            {
                return ExpressionText.Sticker(await DiscordErrors.RunAsync(() => rest.GetStickerAsync(stickerId, cancellationToken: cancellationToken)));
            }

            return ExpressionText.Packs(await DiscordErrors.RunAsync(() => rest.GetStickerPacksAsync(cancellationToken: cancellationToken)));
        }

        if (what == "emoji")
        {
            if (where == "application")
            {
                var app = await bot.IdAsync(cancellationToken);
                return one is { } emojiId
                    ? ExpressionText.Emoji(await DiscordErrors.RunAsync(() => rest.GetApplicationEmojiAsync(app.Value, emojiId, cancellationToken: cancellationToken)))
                    : ExpressionText.Emojis(await DiscordErrors.RunAsync(() => rest.GetApplicationEmojisAsync(app.Value, cancellationToken: cancellationToken)), "application emojis");
            }

            var guild = guilds.Resolve(guildId);
            return one is { } serverEmoji
                ? ExpressionText.Emoji(await DiscordErrors.RunAsync(() => rest.GetGuildEmojiAsync(guild.Value, serverEmoji, cancellationToken: cancellationToken)))
                : ExpressionText.Emojis(await DiscordErrors.RunAsync(() => rest.GetGuildEmojisAsync(guild.Value, cancellationToken: cancellationToken)), "custom emojis");
        }

        var stickerGuild = guilds.Resolve(guildId);
        return one is { } sticker
            ? ExpressionText.Sticker(await DiscordErrors.RunAsync(() => rest.GetGuildStickerAsync(stickerGuild.Value, sticker, cancellationToken: cancellationToken)))
            : ExpressionText.Stickers(await DiscordErrors.RunAsync(() => rest.GetGuildStickersAsync(stickerGuild.Value, cancellationToken: cancellationToken)));
    }

    // ---- write ----

    /// <summary>
    /// Create a custom emoji or sticker (leave id out and give name and the image) or edit one (give id and what changes). kind is emoji
    /// (default) or sticker; scope is server (default) or application (emoji only). Provide the image as base64 (data URI or raw) OR a
    /// direct https image URL. Emoji: PNG, JPEG or GIF up to 256 KB, name 2-32 letters, digits or underscores, optional roles
    /// restriction. Sticker: PNG or GIF up to 512 KB, name 2-30 characters, tags (a few words, comma-separated), optional description. An
    /// image cannot be changed after creation. Sound (kind sound): an MP3 or OGG file up to 512 KB and 5.2 seconds, given in image or
    /// imageUrl, with a name of 2-32 characters, optional volume (0 to 1) and emoji. Not idempotent when it creates
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="kind">emoji, sticker or sound (default emoji)</param>
    /// <param name="scope">server or application (default server)</param>
    /// <param name="id">ID of the emoji, sticker or sound to edit. Leave out to create one</param>
    /// <param name="name">Name (required when creating)</param>
    /// <param name="image">Image (for a sound: the MP3 or OGG audio) as a base64 data URI (e.g. data:image/png;base64,...) or raw base64 text</param>
    /// <param name="imageUrl">Direct https URL to the image or audio file (alternative to the base64 image)</param>
    /// <param name="roles">Emoji only: comma-separated role IDs allowed to use it (an empty string removes the restriction)</param>
    /// <param name="description">Sticker only: description (up to 100 characters)</param>
    /// <param name="tags">Sticker only: comma-separated tags used to find the sticker</param>
    /// <param name="volume">Sound only: volume from 0 to 1 (default 1)</param>
    /// <param name="emoji">Sound only: the emoji shown with it, a Unicode emoji or the ID of one of this server's custom emojis (an empty string removes it)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "save_expression", Title = "Create or edit emoji, sticker or soundboard sound", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [RequiresDiscordPermissions(Permissions.CreateGuildExpressions, Optional = Permissions.ManageGuildExpressions, When = "Manage Expressions is needed to edit expressions made by someone else; application emojis need no permission")]
    [Description("Create a custom emoji or sticker (leave id out and give name and the image) or edit one (give id and what changes). kind is emoji (default) or sticker; scope is server (default) or application (emoji only). " +
        "Provide the image as base64 (data URI or raw) OR a direct https image URL. Emoji: PNG, JPEG or GIF up to 256 KB, name 2-32 letters, digits or underscores, optional roles restriction. " +
        "Sticker: PNG or GIF up to 512 KB, name 2-30 characters, tags (a few words, comma-separated), optional description. An image cannot be changed after creation. " +
        "Sound (kind sound): an MP3 or OGG file up to 512 KB and 5.2 seconds, given in image or imageUrl, with a name of 2-32 characters, optional volume (0 to 1) and emoji. Not idempotent when it creates")]
    public async Task<string> SaveExpression(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("emoji, sticker or sound (default emoji)")] string? kind = null,
        [Description("server or application (default server)")] string? scope = null,
        [Description("ID of the emoji, sticker or sound to edit. Leave out to create one")] string? id = null,
        [Description("Name (required when creating)")] string? name = null,
        [Description("Image (for a sound: the MP3 or OGG audio) as a base64 data URI (e.g. data:image/png;base64,...) or raw base64 text")] string? image = null,
        [Description("Direct https URL to the image or audio file (alternative to the base64 image)")] string? imageUrl = null,
        [Description("Emoji only: comma-separated role IDs allowed to use it (an empty string removes the restriction)")] string? roles = null,
        [Description("Sticker only: description (up to 100 characters)")] string? description = null,
        [Description("Sticker only: comma-separated tags used to find the sticker")] string? tags = null,
        [Description("Sound only: volume from 0 to 1 (default 1)")] double? volume = null,
        [Description("Sound only: the emoji shown with it, a Unicode emoji or the ID of one of this server's custom emojis (an empty string removes it)")] string? emoji = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var (what, where) = ExpressionRules.ReadKind(kind, scope);
        if (where == "standard")
        {
            throw new McpException("Discord's standard sticker packs cannot be changed; use scope server or application.");
        }

        if (what == "sticker" && where == "application")
        {
            throw new McpException("The application owns emojis only; use scope server for stickers.");
        }

        var existing = SnowflakeParser.Optional(id, nameof(id));
        if (what == "sound")
        {
            if (where == "application")
            {
                throw new McpException("The application owns emojis only; use scope server for sounds.");
            }

            if (description is not null || tags is not null || roles is not null)
            {
                throw new McpException("description, tags and roles do not apply to sounds.");
            }

            return await SaveSoundAsync(existing is { } sound ? new SoundId(sound) : null, guildId, name, image, imageUrl, volume, emoji, reason, cancellationToken);
        }

        if (volume is not null || emoji is not null)
        {
            throw new McpException("volume and emoji only apply to sounds.");
        }

        if (what == "emoji")
        {
            if (description is not null || tags is not null)
            {
                throw new McpException("description and tags only apply to stickers.");
            }

            return await SaveEmojiAsync(where, existing is { } emojiNumber ? new EmojiId(emojiNumber) : null, guildId, name, image, imageUrl, roles, reason, cancellationToken);
        }

        if (roles is not null)
        {
            throw new McpException("roles only applies to emojis.");
        }

        return await SaveStickerAsync(existing is { } stickerNumber ? new StickerId(stickerNumber) : null, guildId, name, image, imageUrl, description, tags, reason, cancellationToken);
    }

    /// <summary>Creates or edits an emoji of a server or of the application.</summary>
    /// <param name="where">Where the emoji lives: <c>server</c> or <c>application</c>.</param>
    /// <param name="existing">ID of the emoji to edit, or null to create one.</param>
    /// <param name="guildId">The server ID text, or null for the default.</param>
    /// <param name="name">The emoji name.</param>
    /// <param name="image">The image as base64, or null.</param>
    /// <param name="imageUrl">An https address to download the image from, or null.</param>
    /// <param name="roles">Comma-separated role IDs the emoji is limited to, or null.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> SaveEmojiAsync(
        string where, EmojiId? existing, string? guildId, string? name, string? image, string? imageUrl, string? roles, string? reason, CancellationToken cancellationToken)
    {
        if (where == "application" && roles is not null)
        {
            throw new McpException("roles cannot restrict an application emoji.");
        }

        var emojiName = name is null ? null : ExpressionRules.EmojiName(name);
        var allowed = roles is null ? null : ExpressionRules.Roles(roles);
        var application = where == "application";
        var owner = application ? (await bot.IdAsync(cancellationToken)).Value : guilds.Resolve(guildId).Value;

        if (existing is not { } editing)
        {
            ToolArguments.RequireText(emojiName, nameof(name));
            var picture = await RemoteImage.LoadAsync(image, imageUrl, handler: null, cancellationToken);
            var created = await DiscordErrors.RunAsync(() => ExpressionStore.CreateEmojiAsync(rest, application, owner, emojiName, picture, allowed, reason, cancellationToken), nameof(SaveExpression));
            return $"Created emoji **{created.Name}** (ID: {created.Id.ToString(CultureInfo.InvariantCulture)})";
        }

        if (!string.IsNullOrWhiteSpace(image) || !string.IsNullOrWhiteSpace(imageUrl))
        {
            throw new McpException("An emoji's image cannot be changed after it is created; delete it and create a new one.");
        }

        if (emojiName is null && allowed is null)
        {
            throw new McpException(application ? "Nothing to change: give a new name." : "Nothing to change: give a new name or roles.");
        }

        var updated = await DiscordErrors.RunAsync(() => ExpressionStore.ModifyEmojiAsync(rest, application, owner, editing, emojiName, allowed, reason, cancellationToken), nameof(SaveExpression));
        return $"Updated emoji **{updated.Name}** (ID: {updated.Id.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>Creates or edits a sticker of a server.</summary>
    /// <param name="existing">ID of the sticker to edit, or null to create one.</param>
    /// <param name="guildId">The server ID text, or null for the default.</param>
    /// <param name="name">The sticker name.</param>
    /// <param name="image">The image as base64, or null.</param>
    /// <param name="imageUrl">An https address to download the image from, or null.</param>
    /// <param name="description">The description, or null.</param>
    /// <param name="tags">Comma-separated tags used to find the sticker, or null.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> SaveStickerAsync(
        StickerId? existing, string? guildId, string? name, string? image, string? imageUrl, string? description, string? tags, string? reason, CancellationToken cancellationToken)
    {
        var guild = guilds.Resolve(guildId);
        var tagList = ExpressionRules.StickerFields(name, description, tags);

        if (existing is not { } editing)
        {
            ToolArguments.RequireText(name, nameof(name));
            if (tagList is null)
            {
                throw new McpException("tags is required when creating a sticker: a few comma-separated words.");
            }

            var bytes = await RemoteImage.LoadBytesAsync(image, imageUrl, handler: null, ExpressionRules.MaxStickerBytes, "stickers", cancellationToken);
            var sticker = await DiscordErrors.RunAsync(() => ExpressionStore.CreateStickerAsync(rest, guild, name.Trim(), description, bytes, tagList, reason, cancellationToken), nameof(SaveExpression));
            return $"Created sticker **{sticker.Name}** (ID: {sticker.Id.ToString(CultureInfo.InvariantCulture)})";
        }

        if (!string.IsNullOrWhiteSpace(image) || !string.IsNullOrWhiteSpace(imageUrl))
        {
            throw new McpException("A sticker's image cannot be changed after it is created; delete it and create a new one.");
        }

        if (name is null && description is null && tagList is null)
        {
            throw new McpException("Nothing to change: give a new name, description or tags.");
        }

        var updated = await DiscordErrors.RunAsync(() => ExpressionStore.ModifyStickerAsync(rest, guild, editing, name?.Trim(), description, tagList, reason, cancellationToken), nameof(SaveExpression));
        return $"Updated sticker **{updated.Name}** (ID: {updated.Id.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>
    /// Permanently delete a custom emoji, sticker or soundboard sound. kind is emoji (default), sticker or sound; scope is server (default) or application (emoji
    /// only)
    /// </summary>
    /// <param name="id">ID of the emoji, sticker or sound to delete</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="kind">emoji, sticker or sound (default emoji)</param>
    /// <param name="scope">server or application (default server)</param>
    /// <param name="reason">Reason for the audit log</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "delete_expression", Title = "Delete emoji, sticker or soundboard sound", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ManageGuildExpressions, When = "Application emojis need no permission")]
    [Description("Permanently delete a custom emoji, sticker or soundboard sound. kind is emoji (default), sticker or sound; scope is server (default) or application (emoji only)")]
    public async Task<string> DeleteExpression(
        [Description("ID of the emoji, sticker or sound to delete")] string id,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("emoji, sticker or sound (default emoji)")] string? kind = null,
        [Description("server or application (default server)")] string? scope = null,
        [Description("Reason for the audit log")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var (what, where) = ExpressionRules.ReadKind(kind, scope);
        if (what == "sound")
        {
            return await DeleteSoundAsync(where, guildId, SoundId.Require(id, nameof(id)), reason, cancellationToken);
        }

        if (where == "standard" || (what == "sticker" && where == "application"))
        {
            throw new McpException(where == "standard" ? "Discord's standard sticker packs cannot be deleted." : "The application owns emojis only; use scope server for stickers.");
        }

        var target = SnowflakeParser.Require(id, nameof(id));
        if (what == "sticker")
        {
            var guild = guilds.Resolve(guildId);
            var sticker = await DiscordErrors.RunAsync(() => ExpressionStore.DeleteStickerAsync(rest, guild, new StickerId(target), reason, cancellationToken));
            return $"Deleted sticker **{sticker.Name}** (ID: {id.Trim()})";
        }

        var application = where == "application";
        var owner = application ? (await bot.IdAsync(cancellationToken)).Value : guilds.Resolve(guildId).Value;
        var removed = await DiscordErrors.RunAsync(() => ExpressionStore.DeleteEmojiAsync(rest, application, owner, new EmojiId(target), reason, cancellationToken));
        return $"Deleted emoji **{removed.Name}** (ID: {id.Trim()})";
    }
}
