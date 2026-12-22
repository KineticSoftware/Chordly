using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Access;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;

namespace Chordly.Tools.Emojis;

/// <summary>The soundboard half of the expression tools. NetCord has no soundboard methods, so these use raw requests.</summary>
public sealed partial class EmojiTools
{
    private const int MaxSoundBytes = 512 * 1024;
    private const int MaxSoundName = 32;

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
            var defaults = await DiscordErrors.RunAsync(() => RawRest.GetAsync(rest, $"/soundboard-default-sounds", cancellationToken), nameof(GetExpressions));
            var all = defaults as JsonArray ?? [];
            if (one is { } wanted)
            {
                var match = all.FirstOrDefault(s => s?["sound_id"]?.ToString() == wanted.ToString(CultureInfo.InvariantCulture));
                return match is null ? throw new McpException($"Discord has no default sound {wanted}.") : DescribeSound(match);
            }

            return all.Count == 0 ? "No default sounds found." : ListText.Build("default sounds", all.Count, (IReadOnlyList<JsonNode?>)[.. all], static (sb, s) => sb.Append(DescribeSound(s)));
        }

        var guild = guilds.Resolve(guildId);
        if (one is { } soundId)
        {
            return DescribeSound(await DiscordErrors.RunAsync(() => RawRest.GetAsync(rest, $"/guilds/{guild}/soundboard-sounds/{soundId}", cancellationToken), nameof(GetExpressions)) ?? throw new McpException("Discord sent no sound."));
        }

        var answer = await DiscordErrors.RunAsync(() => RawRest.GetAsync(rest, $"/guilds/{guild}/soundboard-sounds", cancellationToken), nameof(GetExpressions));
        var sounds = answer?["items"] as JsonArray ?? [];
        return sounds.Count == 0
            ? "No soundboard sounds found on this server."
            : ListText.Build("soundboard sounds", sounds.Count, (IReadOnlyList<JsonNode?>)[.. sounds], static (sb, s) => sb.Append(DescribeSound(s)));
    }

    /// <summary>One line describing a sound: name, ID, volume, emoji, availability and who made it.</summary>
    /// <param name="sound">The sound as Discord sent it.</param>
    /// <returns>The line.</returns>
    private static string DescribeSound(JsonNode? sound)
    {
        var emoji = sound?["emoji_name"]?.ToString() ?? sound?["emoji_id"]?.ToString();
        return $"- {sound?["name"]} (ID: {sound?["sound_id"]}) | volume {sound?["volume"]}"
            + (emoji is null ? string.Empty : $" | emoji {emoji}")
            + (sound?["available"]?.GetValue<bool>() == false ? " | not available (needs more server boosts)" : string.Empty)
            + (sound?["user"]?["username"] is { } maker ? $" | by {maker}" : string.Empty);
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
        if (name is not null)
        {
            ToolArguments.Range(name.Trim().Length, 2, MaxSoundName, "name length");
        }

        if (volume is { } level && !(level is >= 0 and <= 1))
        {
            throw new McpException("volume must be between 0 and 1.");
        }

        var body = new JsonObject();
        if (name is not null)
        {
            body["name"] = name.Trim();
        }

        body.Set("volume", volume);

        if (emoji is not null)
        {
            var text = emoji.Trim();
            if (text.Length == 0)
            {
                body["emoji_id"] = null;
                body["emoji_name"] = null;
            }
            else if (!text.AsSpan().ContainsAnyExceptInRange('0', '9'))
            {
                body["emoji_id"] = SnowflakeParser.Require(text, nameof(emoji)).ToString(CultureInfo.InvariantCulture);
            }
            else if (text.Length <= MaxSoundName)
            {
                body["emoji_name"] = text;
            }
            else
            {
                throw new McpException("emoji must be a single Unicode emoji or the ID of a custom emoji.");
            }
        }

        if (existing is not { } editing)
        {
            ToolArguments.RequireText(name, nameof(name));
            var bytes = await RemoteImage.LoadBytesAsync(audio, audioUrl, handler: null, MaxSoundBytes, "sounds", cancellationToken, nameof(audio), nameof(audioUrl));
            body["sound"] = $"data:{SoundType(bytes)};base64,{Convert.ToBase64String(bytes)}";
            var created = await DiscordErrors.RunAsync(() => RawRest.SendAsync(rest, HttpMethod.Post, $"/guilds/{guild}/soundboard-sounds", body, ToolArguments.Reason(reason), cancellationToken));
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

        var updated = await DiscordErrors.RunAsync(() => RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/soundboard-sounds/{editing}", body, ToolArguments.Reason(reason), cancellationToken));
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
        var found = await DiscordErrors.RunAsync(async () =>
        {
            var sound = await RawRest.GetAsync(rest, $"/guilds/{guild}/soundboard-sounds/{target}", cancellationToken);
            await RawRest.SendEmptyAsync(rest, HttpMethod.Delete, $"/guilds/{guild}/soundboard-sounds/{target}", ToolArguments.Reason(reason), cancellationToken);
            return sound;
        });

        return $"Deleted sound **{found?["name"]}** (ID: {target.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>Works out the audio type Discord expects from the first bytes: MP3 or OGG.</summary>
    /// <param name="bytes">The audio bytes.</param>
    /// <returns>The media type.</returns>
    private static string SoundType(byte[] bytes)
        => bytes is [(byte)'O', (byte)'g', (byte)'g', (byte)'S', ..]
            ? "audio/ogg"
            : bytes is [(byte)'I', (byte)'D', (byte)'3', ..] or [0xFF, >= 0xE0, ..]
                ? "audio/mpeg"
                : throw new McpException("The sound must be an MP3 or OGG file.");
}
