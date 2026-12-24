using System.Globalization;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Emojis;

/// <summary>A server's soundboard and Discord's default sounds. NetCord has no soundboard methods, so these use raw requests.</summary>
internal static class Soundboard
{
    private const int MaxSoundName = 32;

    /// <summary>The largest sound file Discord takes.</summary>
    public const int MaxSoundBytes = 512 * 1024;

    /// <summary>Checks the name, volume and emoji of a sound, each when given, and puts them in a request body.</summary>
    /// <param name="name">The sound name, or null.</param>
    /// <param name="volume">The volume from 0 to 1, or null.</param>
    /// <param name="emoji">A Unicode emoji, a custom emoji ID, an empty string to remove it, or null to leave it.</param>
    /// <returns>The body.</returns>
    public static JsonObject Fields(string? name, double? volume, string? emoji)
    {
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
                body["emoji_id"] = EmojiId.Require(text, nameof(emoji)).ToString(CultureInfo.InvariantCulture);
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

        return body;
    }

    /// <summary>The audio as the data URI Discord takes, with the type worked out from its first bytes: MP3 or OGG.</summary>
    /// <param name="bytes">The audio bytes.</param>
    /// <returns>The data URI.</returns>
    public static string DataUri(byte[] bytes)
    {
        var type = bytes is [(byte)'O', (byte)'g', (byte)'g', (byte)'S', ..]
            ? "audio/ogg"
            : bytes is [(byte)'I', (byte)'D', (byte)'3', ..] or [0xFF, >= 0xE0, ..]
                ? "audio/mpeg"
                : throw new McpException("The sound must be an MP3 or OGG file.");

        // Written straight into the one string: formatting the base64 first would build the file's text twice.
        var length = "data:".Length + type.Length + ";base64,".Length + ((bytes.Length + 2) / 3 * 4);
        return string.Create(length, (type, bytes), static (span, state) =>
        {
            span.TryWrite($"data:{state.type};base64,", out var written);
            Convert.TryToBase64Chars(state.bytes, span[written..], out _);
        });
    }

    /// <summary>Discord's default sounds.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static Task<JsonNode?> DefaultsAsync(RestClient rest, CancellationToken cancellationToken)
        => RawRest.GetAsync(rest, $"/soundboard-default-sounds", cancellationToken);

    /// <summary>Picks one of the default sounds.</summary>
    /// <param name="sounds">The default sounds.</param>
    /// <param name="id">ID of the sound.</param>
    /// <returns>The sound.</returns>
    public static JsonNode Default(JsonArray sounds, SoundId id)
    {
        var wanted = id.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < sounds.Count; i++)
        {
            if (sounds[i] is { } sound && sound["sound_id"]?.ToString() == wanted)
            {
                return sound;
            }
        }

        throw new McpException($"Discord has no default sound {id}.");
    }

    /// <summary>One sound of a server.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="sound">ID of the sound.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static Task<JsonNode?> GetAsync(RestClient rest, GuildId guild, SoundId sound, CancellationToken cancellationToken)
        => RawRest.GetAsync(rest, $"/guilds/{guild}/soundboard-sounds/{sound}", cancellationToken);

    /// <summary>The sounds of a server.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer, with the sounds under <c>items</c>.</returns>
    public static Task<JsonNode?> ListAsync(RestClient rest, GuildId guild, CancellationToken cancellationToken)
        => RawRest.GetAsync(rest, $"/guilds/{guild}/soundboard-sounds", cancellationToken);

    /// <summary>Creates a sound.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="body">The fields, with the audio.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new sound.</returns>
    public static Task<JsonNode?> CreateAsync(RestClient rest, GuildId guild, JsonObject body, string? reason, CancellationToken cancellationToken)
        => RawRest.SendAsync(rest, HttpMethod.Post, $"/guilds/{guild}/soundboard-sounds", body, ToolArguments.Reason(reason), cancellationToken);

    /// <summary>Edits a sound.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="sound">ID of the sound.</param>
    /// <param name="body">The fields to change.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The sound as it is now.</returns>
    public static Task<JsonNode?> ModifyAsync(RestClient rest, GuildId guild, SoundId sound, JsonObject body, string? reason, CancellationToken cancellationToken)
        => RawRest.SendAsync(rest, HttpMethod.Patch, $"/guilds/{guild}/soundboard-sounds/{sound}", body, ToolArguments.Reason(reason), cancellationToken);

    /// <summary>Deletes a sound.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="sound">ID of the sound.</param>
    /// <param name="reason">Reason for the audit log, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The sound as it was.</returns>
    public static async Task<JsonNode?> DeleteAsync(RestClient rest, GuildId guild, SoundId sound, string? reason, CancellationToken cancellationToken)
    {
        var found = await GetAsync(rest, guild, sound, cancellationToken);
        await RawRest.SendEmptyAsync(rest, HttpMethod.Delete, $"/guilds/{guild}/soundboard-sounds/{sound}", ToolArguments.Reason(reason), cancellationToken);
        return found;
    }
}
