using Chordly.Common;
using NetCord.Rest;
using NetCord;

namespace Chordly.Emojis;

/// <summary>
/// Creating, editing and deleting emojis and stickers. An emoji belongs to a server or to the bot's application, which have routes
/// of their own; <c>application</c> says which, and <c>owner</c> is then the server's or the application's ID.
/// </summary>
internal static class ExpressionStore
{
    /// <summary>Creates an emoji.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="application">Whether the application owns it.</param>
    /// <param name="owner">ID of the server or application.</param>
    /// <param name="name">The name.</param>
    /// <param name="picture">The image.</param>
    /// <param name="roles">Roles that may use a server's emoji; null or empty for everyone.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new emoji.</returns>
    public static async Task<CustomEmoji> CreateEmojiAsync(
        RestClient rest, bool application, ulong owner, string name, ImageProperties picture, List<ulong>? roles, string? reason, CancellationToken cancellationToken)
        => application
            ? await rest.CreateApplicationEmojiAsync(owner, new ApplicationEmojiProperties(name, picture), ToolArguments.Reason(reason), cancellationToken)
            : await rest.CreateGuildEmojiAsync(
                owner,
                new GuildEmojiProperties(name, picture) { AllowedRoles = roles is { Count: > 0 } ? roles : null },
                ToolArguments.Reason(reason),
                cancellationToken);

    /// <summary>Renames an emoji and, for a server's, changes who may use it.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="application">Whether the application owns it.</param>
    /// <param name="owner">ID of the server or application.</param>
    /// <param name="emoji">ID of the emoji.</param>
    /// <param name="name">The new name, or null.</param>
    /// <param name="roles">The roles that may use it, empty for everyone, or null to leave them.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The emoji as it is now.</returns>
    public static async Task<CustomEmoji> ModifyEmojiAsync(
        RestClient rest, bool application, ulong owner, EmojiId emoji, string? name, List<ulong>? roles, string? reason, CancellationToken cancellationToken)
        => application
            ? await rest.ModifyApplicationEmojiAsync(owner, emoji.Value, options => options.Name = name, ToolArguments.Reason(reason), cancellationToken)
            : await rest.ModifyGuildEmojiAsync(
                owner,
                emoji.Value,
                options =>
                {
                    options.Name = name;
                    options.AllowedRoles = roles;
                },
                ToolArguments.Reason(reason),
                cancellationToken);

    /// <summary>Deletes an emoji.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="application">Whether the application owns it.</param>
    /// <param name="owner">ID of the server or application.</param>
    /// <param name="emoji">ID of the emoji.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The emoji as it was.</returns>
    public static async Task<CustomEmoji> DeleteEmojiAsync(
        RestClient rest, bool application, ulong owner, EmojiId emoji, string? reason, CancellationToken cancellationToken)
    {
        if (application)
        {
            var owned = await rest.GetApplicationEmojiAsync(owner, emoji.Value, cancellationToken: cancellationToken);
            await rest.DeleteApplicationEmojiAsync(owner, emoji.Value, ToolArguments.Reason(reason), cancellationToken);
            return owned;
        }

        var found = await rest.GetGuildEmojiAsync(owner, emoji.Value, cancellationToken: cancellationToken);
        await rest.DeleteGuildEmojiAsync(owner, emoji.Value, ToolArguments.Reason(reason), cancellationToken);
        return found;
    }

    /// <summary>Creates a sticker.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="name">The name.</param>
    /// <param name="description">The description, or null.</param>
    /// <param name="image">The PNG or GIF file.</param>
    /// <param name="tags">The tags.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new sticker.</returns>
    public static Task<GuildSticker> CreateStickerAsync(
        RestClient rest, GuildId guild, string name, string? description, byte[] image, string[] tags, string? reason, CancellationToken cancellationToken)
    {
        var format = ExpressionRules.StickerFormatOf(image);
        return rest.CreateGuildStickerAsync(
            guild.Value,
            new GuildStickerProperties(new AttachmentProperties(name, new MemoryStream(image)) { Description = description }, format, tags),
            ToolArguments.Reason(reason),
            cancellationToken);
    }

    /// <summary>Changes a sticker's name, description or tags; what is null is left as it is.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="sticker">ID of the sticker.</param>
    /// <param name="name">The new name, or null.</param>
    /// <param name="description">The new description, or null.</param>
    /// <param name="tags">The new tags, or null.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The sticker as it is now.</returns>
    public static Task<GuildSticker> ModifyStickerAsync(
        RestClient rest, GuildId guild, StickerId sticker, string? name, string? description, string[]? tags, string? reason, CancellationToken cancellationToken)
        => rest.ModifyGuildStickerAsync(
            guild.Value,
            sticker.Value,
            options =>
            {
                options.Name = name;
                options.Description = description;
                options.Tags = tags is null ? null : string.Join(',', tags);
            },
            ToolArguments.Reason(reason),
            cancellationToken);

    /// <summary>Deletes a sticker.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="sticker">ID of the sticker.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The sticker as it was.</returns>
    public static async Task<GuildSticker> DeleteStickerAsync(RestClient rest, GuildId guild, StickerId sticker, string? reason, CancellationToken cancellationToken)
    {
        var found = await rest.GetGuildStickerAsync(guild.Value, sticker.Value, cancellationToken: cancellationToken);
        await rest.DeleteGuildStickerAsync(guild.Value, sticker.Value, ToolArguments.Reason(reason), cancellationToken);
        return found;
    }
}
