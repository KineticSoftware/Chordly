using Chordly.Emojis;
using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Identity;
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
    private const int MaxStickerBytes = 512 * 1024;

    private static readonly (string Word, string Value)[] s_kinds = [("emoji", "emoji"), ("sticker", "sticker"), ("sound", "sound")];
    private static readonly (string Word, string Value)[] s_scopes = [("server", "server"), ("application", "application"), ("standard", "standard")];

    /// <summary>Matches a valid emoji or sticker name: 2 to 32 letters, digits and underscores.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex("^[A-Za-z0-9_]{2,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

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
        var (what, where) = Parse(kind, scope);
        var one = SnowflakeParser.Optional(id, nameof(id));
        if (what == "sound")
        {
            return await GetSoundsAsync(where, guildId, one, cancellationToken);
        }

        if (where == "standard")
        {
            if (what != "sticker")
            {
                throw new McpException("Discord's standard packs only hold stickers: use kind sticker with scope standard.");
            }

            if (one is { } stickerId)
            {
                return DescribeSticker(await DiscordErrors.RunAsync(() => rest.GetStickerAsync(stickerId, cancellationToken: cancellationToken)));
            }

            var packs = await DiscordErrors.RunAsync(() => rest.GetStickerPacksAsync(cancellationToken: cancellationToken));
            return packs.Count == 0
                ? "No sticker packs found."
                : ListText.Build("sticker packs", packs.Count, packs, static (sb, p) =>
                {
                    sb.Append("- ").Append(p.Name).Append(" (").Append(p.Stickers.Count).Append(" stickers): ");
                    for (var i = 0; i < p.Stickers.Count; i++)
                    {
                        sb.Append(i == 0 ? string.Empty : ", ").Append(p.Stickers[i].Name).Append(" (ID: ").Append(p.Stickers[i].Id).Append(')');
                    }
                });
        }

        if (what == "emoji")
        {
            if (where == "application")
            {
                var app = await bot.IdAsync(cancellationToken);
                return one is { } emojiId
                    ? DescribeEmoji(await DiscordErrors.RunAsync(() => rest.GetApplicationEmojiAsync(app, emojiId, cancellationToken: cancellationToken)))
                    : ListEmojis(await DiscordErrors.RunAsync(() => rest.GetApplicationEmojisAsync(app, cancellationToken: cancellationToken)), "application emojis");
            }

            var guild = guilds.Resolve(guildId);
            return one is { } serverEmoji
                ? DescribeEmoji(await DiscordErrors.RunAsync(() => rest.GetGuildEmojiAsync(guild, serverEmoji, cancellationToken: cancellationToken)))
                : ListEmojis(await DiscordErrors.RunAsync(() => rest.GetGuildEmojisAsync(guild, cancellationToken: cancellationToken)), "custom emojis");
        }

        var stickerGuild = guilds.Resolve(guildId);
        if (one is { } sticker)
        {
            return DescribeSticker(await DiscordErrors.RunAsync(() => rest.GetGuildStickerAsync(stickerGuild, sticker, cancellationToken: cancellationToken)));
        }

        var stickers = await DiscordErrors.RunAsync(() => rest.GetGuildStickersAsync(stickerGuild, cancellationToken: cancellationToken));
        return stickers.Count == 0
            ? "No custom stickers found on this server."
            : ListText.Build("custom stickers", stickers.Count, stickers, static (sb, s) => sb.Append("- ").Append(s.Name).Append(" (ID: ").Append(s.Id).Append(") | ").Append(s.Format).Append(" | tags: ").AppendJoin(", ", s.Tags));
    }

    /// <summary>Lists emojis, or says there are none.</summary>
    /// <param name="emojis">The emojis.</param>
    /// <param name="header">What they are, for the first line.</param>
    /// <typeparam name="T">The kind of emoji.</typeparam>
    /// <returns>The text.</returns>
    private static string ListEmojis<T>(IReadOnlyList<T> emojis, string header)
        where T : CustomEmoji
        => emojis.Count == 0
            ? $"No {header} found."
            : ListText.Build(
                header,
                emojis.Count,
                emojis,
                static (sb, e) =>
                {
                    sb.Append("- ").Append(e.Name).Append(" (ID: ").Append(e.Id).Append(')');
                    if (e.Animated)
                    {
                        sb.Append(" [animated]");
                    }
                });

    /// <summary>One emoji as text, with the roles it is limited to.</summary>
    /// <param name="emoji">The emoji.</param>
    /// <returns>The text.</returns>
    private static string DescribeEmoji(CustomEmoji emoji)
    {
        var text = $"Emoji: **{emoji.Name}** (ID: {emoji.Id.ToString(CultureInfo.InvariantCulture)})\nAnimated: {emoji.Animated}";
        if (emoji is GuildEmoji guildEmoji)
        {
            var restriction = guildEmoji.AllowedRoles is { Count: > 0 } roles ? string.Join(", ", roles) : "everyone";
            text += $"\nUsable by roles: {restriction}";
        }

        return text + $"\nUsage: <{(emoji.Animated ? "a" : string.Empty)}:{emoji.Name}:{emoji.Id.ToString(CultureInfo.InvariantCulture)}>";
    }

    /// <summary>One sticker as text.</summary>
    /// <param name="sticker">The sticker.</param>
    /// <returns>The text.</returns>
    private static string DescribeSticker(Sticker sticker)
        => $"Sticker: **{sticker.Name}** (ID: {sticker.Id.ToString(CultureInfo.InvariantCulture)})\nFormat: {sticker.Format}\nDescription: {(string.IsNullOrEmpty(sticker.Description) ? "none" : sticker.Description)}\nTags: {(sticker.Tags.Count == 0 ? "none" : string.Join(", ", sticker.Tags))}";

    /// <summary>Reads the kind (emoji or sticker) and scope (server, application or standard) parameters, with their defaults.</summary>
    /// <param name="kind">The kind word, or null.</param>
    /// <param name="scope">The scope word, or null.</param>
    /// <returns>The kind and the scope.</returns>
    private static (string Kind, string Scope) Parse(string? kind, string? scope)
        => (kind is null ? "emoji" : ToolArguments.Choice(kind, nameof(kind), s_kinds),
            scope is null ? "server" : ToolArguments.Choice(scope, nameof(scope), s_scopes));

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
        var (what, where) = Parse(kind, scope);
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

            return await SaveSoundAsync(existing, guildId, name, image, imageUrl, volume, emoji, reason, cancellationToken);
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

            return await SaveEmojiAsync(where, existing, guildId, name, image, imageUrl, roles, reason, cancellationToken);
        }

        if (roles is not null)
        {
            throw new McpException("roles only applies to emojis.");
        }

        return await SaveStickerAsync(existing, guildId, name, image, imageUrl, description, tags, reason, cancellationToken);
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
        string where, ulong? existing, string? guildId, string? name, string? image, string? imageUrl, string? roles, string? reason, CancellationToken cancellationToken)
    {
        if (where == "application" && roles is not null)
        {
            throw new McpException("roles cannot restrict an application emoji.");
        }

        var emojiName = name is null ? null : ValidName(name);
        var allowed = roles is null ? null : ParseRoles(roles);
        var app = where == "application" ? await bot.IdAsync(cancellationToken) : 0;
        var guild = where == "server" ? guilds.Resolve(guildId) : 0;

        if (existing is not { } editing)
        {
            ToolArguments.RequireText(emojiName, nameof(name));
            var picture = await EmojiImage.LoadAsync(image, imageUrl, handler: null, cancellationToken);
            CustomEmoji created = where == "application"
                ? await DiscordErrors.RunAsync(() => rest.CreateApplicationEmojiAsync(app, new ApplicationEmojiProperties(emojiName, picture), ToolArguments.Reason(reason), cancellationToken))
                : await DiscordErrors.RunAsync(() => rest.CreateGuildEmojiAsync(
                    guild,
                    new GuildEmojiProperties(emojiName, picture) { AllowedRoles = allowed is { Count: > 0 } ? allowed : null },
                    ToolArguments.Reason(reason),
                    cancellationToken));
            return $"Created emoji **{created.Name}** (ID: {created.Id.ToString(CultureInfo.InvariantCulture)})";
        }

        if (!string.IsNullOrWhiteSpace(image) || !string.IsNullOrWhiteSpace(imageUrl))
        {
            throw new McpException("An emoji's image cannot be changed after it is created; delete it and create a new one.");
        }

        if (emojiName is null && allowed is null)
        {
            throw new McpException(where == "application" ? "Nothing to change: give a new name." : "Nothing to change: give a new name or roles.");
        }

        CustomEmoji updated = where == "application"
            ? await DiscordErrors.RunAsync(() => rest.ModifyApplicationEmojiAsync(app, editing, options => options.Name = emojiName, ToolArguments.Reason(reason), cancellationToken))
            : await DiscordErrors.RunAsync(() => rest.ModifyGuildEmojiAsync(
                guild,
                editing,
                options =>
                {
                    options.Name = emojiName;
                    options.AllowedRoles = allowed;
                },
                ToolArguments.Reason(reason),
                cancellationToken));

        return $"Updated emoji **{updated.Name}** (ID: {updated.Id.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>Creates or edits a sticker of a server.</summary>
    /// <param name="existing">ID of the sticker to edit, or null to create one.</param>
    /// <param name="guildId">The server ID text, or null for the default.</param>
    /// <param name="name">The sticker name.</param>
    /// <param name="image">The image as base64, or null.</param>
    /// <param name="imageUrl">An https address to download the image from, or null.</param>
    /// <param name="description">The description, or null.</param>
    /// <param name="tags">The tag that represents the sticker as an emoji name.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> SaveStickerAsync(
        ulong? existing, string? guildId, string? name, string? image, string? imageUrl, string? description, string? tags, string? reason, CancellationToken cancellationToken)
    {
        var guild = guilds.Resolve(guildId);
        if (name is not null)
        {
            ToolArguments.Range(name.Trim().Length, 2, 30, "name length");
        }

        if (description is { Length: > 100 })
        {
            throw new McpException($"description is {description.Length} characters; Discord allows at most 100.");
        }

        var tagList = tags is null ? null : ToolArguments.Words(tags);
        if (tagList is not null && (tagList.Length == 0 || ToolArguments.JoinedLength(tagList) > 200))
        {
            throw new McpException("tags must hold at least one word and be at most 200 characters in all.");
        }

        if (existing is not { } editing)
        {
            ToolArguments.RequireText(name, nameof(name));
            if (tagList is null)
            {
                throw new McpException("tags is required when creating a sticker: a few comma-separated words.");
            }

            var bytes = await EmojiImage.LoadBytesAsync(image, imageUrl, handler: null, MaxStickerBytes, "stickers", cancellationToken);
            var format = DetectStickerFormat(bytes);
            var sticker = await DiscordErrors.RunAsync(() => rest.CreateGuildStickerAsync(
                guild,
                new GuildStickerProperties(new AttachmentProperties(name.Trim(), new MemoryStream(bytes)) { Description = description }, format, tagList),
                ToolArguments.Reason(reason),
                cancellationToken));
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

        var updated = await DiscordErrors.RunAsync(() => rest.ModifyGuildStickerAsync(
            guild,
            editing,
            options =>
            {
                options.Name = name?.Trim();
                options.Description = description;
                options.Tags = tagList is null ? null : string.Join(',', tagList);
            },
            ToolArguments.Reason(reason),
            cancellationToken));

        return $"Updated sticker **{updated.Name}** (ID: {updated.Id.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>Stickers are PNG (also APNG, which looks the same to a file check) or GIF.</summary>
    /// <param name="bytes">The image bytes.</param>
    /// <returns>The sticker format.</returns>
    private static StickerFormat DetectStickerFormat(byte[] bytes)
    {
        try
        {
            return ImageLoader.Detect(bytes, "The sticker image") switch
            {
                ImageFormat.Png => StickerFormat.Png,
                ImageFormat.Gif => StickerFormat.Gif,
                _ => throw new McpException("A sticker image must be PNG or GIF."),
            };
        }
        catch (ArgumentException ex)
        {
            throw new McpException("A sticker image must be PNG or GIF.", ex);
        }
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
        var (what, where) = Parse(kind, scope);
        if (what == "sound")
        {
            return await DeleteSoundAsync(where, guildId, SnowflakeParser.Require(id, nameof(id)), reason, cancellationToken);
        }

        if (where == "standard" || (what == "sticker" && where == "application"))
        {
            throw new McpException(where == "standard" ? "Discord's standard sticker packs cannot be deleted." : "The application owns emojis only; use scope server for stickers.");
        }

        var target = SnowflakeParser.Require(id, nameof(id));
        if (what == "sticker")
        {
            var guild = guilds.Resolve(guildId);
            var sticker = await DiscordErrors.RunAsync(async () =>
            {
                var found = await rest.GetGuildStickerAsync(guild, target, cancellationToken: cancellationToken);
                await rest.DeleteGuildStickerAsync(guild, target, ToolArguments.Reason(reason), cancellationToken);
                return found;
            });
            return $"Deleted sticker **{sticker.Name}** (ID: {id.Trim()})";
        }

        if (where == "application")
        {
            var app = await bot.IdAsync(cancellationToken);
            var found = await DiscordErrors.RunAsync(async () =>
            {
                var emoji = await rest.GetApplicationEmojiAsync(app, target, cancellationToken: cancellationToken);
                await rest.DeleteApplicationEmojiAsync(app, target, ToolArguments.Reason(reason), cancellationToken);
                return emoji;
            });
            return $"Deleted emoji **{found.Name}** (ID: {id.Trim()})";
        }

        var serverGuild = guilds.Resolve(guildId);
        var removed = await DiscordErrors.RunAsync(async () =>
        {
            var found = await rest.GetGuildEmojiAsync(serverGuild, target, cancellationToken: cancellationToken);
            await rest.DeleteGuildEmojiAsync(serverGuild, target, ToolArguments.Reason(reason), cancellationToken);
            return found;
        });

        return $"Deleted emoji **{removed.Name}** (ID: {id.Trim()})";
    }

    /// <summary>Checks a name against <see cref="NamePattern"/> and trims it.</summary>
    /// <param name="name">The name given.</param>
    /// <returns>The trimmed name.</returns>
    private static string ValidName(string name)
        => NamePattern().IsMatch(name.Trim())
            ? name.Trim()
            : throw new McpException("Emoji name must be 2-32 characters: letters, digits and underscores only.");

    /// <summary>Parses a comma-separated list of role IDs.</summary>
    /// <param name="roles">The comma-separated IDs, or null.</param>
    /// <returns>The role IDs.</returns>
    private static List<ulong> ParseRoles(string? roles)
        => [.. ToolArguments.Ids(roles, "roles")];
}
