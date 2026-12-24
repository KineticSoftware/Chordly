using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Access;
using Chordly.Common;
using Chordly.Emojis;
using Chordly.Images;
using ModelContextProtocol;

namespace Chordly.Tools.Emojis;

/// <summary>The soundboard half of the expression tools. NetCord has no soundboard methods, so these use raw requests.</summary>
public sealed partial class EmojiTools
{
    /// <summary>Lists the soundboard sounds of a server, or Discord's default sounds, or shows one of them.</summary>
    /// <param name="where">server or standard (application does not apply to sounds).</param>
    /// <param name="guildId">The server ID text, or null for the default.</param>
    /// <param name="one">ID of the sound to show, or null to list them.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text for the model.</returns>
    private async Task<string> GetSoundsAsync(string where, string? guildId, ulong? one, CancellationToken cancellationToken)
    {
        if (where == "application")
        {
            throw new McpException("The application owns emojis only; use scope server or standard for sounds.");
        }

        if (where == "standard")
        {
            var defaults = await DiscordErrors.RunAsync(() => Soundboard.DefaultsAsync(rest, cancellationToken), nameof(GetExpressions));
            var all = defaults as JsonArray ?? [];
            if (one is { } wanted)
            {
                return ExpressionText.Sound(Soundboard.Default(all, wanted));
            }

            return all.Count == 0 ? "No default sounds found." : ExpressionText.Sounds("default sounds", all);
        }

        var guild = guilds.Resolve(guildId);
        if (one is { } soundId)
        {
            return ExpressionText.Sound(await DiscordErrors.RunAsync(() => Soundboard.GetAsync(rest, guild, new SoundId(soundId), cancellationToken), nameof(GetExpressions)) ?? throw new McpException("Discord sent no sound."));
        }

        var answer = await DiscordErrors.RunAsync(() => Soundboard.ListAsync(rest, guild, cancellationToken), nameof(GetExpressions));
        var sounds = answer?["items"] as JsonArray ?? [];
        return sounds.Count == 0 ? "No soundboard sounds found on this server." : ExpressionText.Sounds("soundboard sounds", sounds);
    }

    /// <summary>Creates or edits a soundboard sound of a server.</summary>
    /// <param name="existing">ID of the sound to edit, or null to create one.</param>
    /// <param name="guildId">The server ID text, or null for the default.</param>
    /// <param name="name">The sound name.</param>
    /// <param name="audio">The audio as base64, or null.</param>
    /// <param name="audioUrl">An https address to download the audio from, or null.</param>
    /// <param name="volume">The volume from 0 to 1, or null.</param>
    /// <param name="emoji">A Unicode emoji, a custom emoji ID, an empty string to remove it, or null to leave it.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> SaveSoundAsync(
        ulong? existing, string? guildId, string? name, string? audio, string? audioUrl, double? volume, string? emoji, string? reason, CancellationToken cancellationToken)
    {
        var guild = guilds.Resolve(guildId);
        var body = Soundboard.Fields(name, volume, emoji);

        if (existing is not { } editing)
        {
            ToolArguments.RequireText(name, nameof(name));
            var bytes = await RemoteImage.LoadBytesAsync(audio, audioUrl, handler: null, Soundboard.MaxSoundBytes, "sounds", cancellationToken, nameof(audio), nameof(audioUrl));
            body["sound"] = Soundboard.DataUri(bytes);
            var created = await DiscordErrors.RunAsync(() => Soundboard.CreateAsync(rest, guild, body, reason, cancellationToken), nameof(SaveExpression));
            return $"Created sound **{created?["name"]}** (ID: {created?["sound_id"]})";
        }

        if (!string.IsNullOrWhiteSpace(audio) || !string.IsNullOrWhiteSpace(audioUrl))
        {
            throw new McpException("A sound's audio cannot be changed after it is created; delete it and create a new one.");
        }

        if (body.Count == 0)
        {
            throw new McpException("Nothing to change: give a new name, volume or emoji.");
        }

        var updated = await DiscordErrors.RunAsync(() => Soundboard.ModifyAsync(rest, guild, new SoundId(editing), body, reason, cancellationToken), nameof(SaveExpression));
        return $"Updated sound **{updated?["name"]}** (ID: {updated?["sound_id"]})";
    }

    /// <summary>Deletes a soundboard sound of a server.</summary>
    /// <param name="where">server (the only scope sounds have besides standard).</param>
    /// <param name="guildId">The server ID text, or null for the default.</param>
    /// <param name="target">ID of the sound.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The answer text.</returns>
    private async Task<string> DeleteSoundAsync(string where, string? guildId, ulong target, string? reason, CancellationToken cancellationToken)
    {
        if (where != "server")
        {
            throw new McpException(where == "standard" ? "Discord's default sounds cannot be deleted." : "The application owns emojis only; use scope server for sounds.");
        }

        var guild = guilds.Resolve(guildId);
        var found = await DiscordErrors.RunAsync(() => Soundboard.DeleteAsync(rest, guild, new SoundId(target), reason, cancellationToken), nameof(DeleteExpression));
        return $"Deleted sound **{found?["name"]}** (ID: {target.ToString(CultureInfo.InvariantCulture)})";
    }
}
