using System.Collections.Frozen;
using System.Globalization;
using ModelContextProtocol;
using NetCord;

namespace Chordly.Access;

/// <summary>
/// Reads permission sets given as a raw bitfield and/or a comma-separated list of names. Names are accepted in
/// upper-case Discord style (<c>VIEW_CHANNEL</c>, <c>MESSAGE_SEND</c>), as NetCord names (<c>SendMessages</c>) and as
/// the Developer Portal labels (<c>Send Messages</c>).
/// </summary>
internal static class PermissionNames
{
    private static readonly Dictionary<string, Permissions> s_aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CREATE_INSTANT_INVITE"] = Permissions.CreateInstantInvite,
        ["KICK_MEMBERS"] = Permissions.KickUsers,
        ["BAN_MEMBERS"] = Permissions.BanUsers,
        ["MANAGE_CHANNEL"] = Permissions.ManageChannels,
        ["MANAGE_SERVER"] = Permissions.ManageGuild,
        ["MESSAGE_ADD_REACTION"] = Permissions.AddReactions,
        ["VIEW_AUDIT_LOGS"] = Permissions.ViewAuditLog,
        ["PRIORITY_SPEAKER"] = Permissions.PrioritySpeaker,
        ["VOICE_STREAM"] = Permissions.Stream,
        ["VIEW_CHANNEL"] = Permissions.ViewChannel,
        ["MESSAGE_SEND"] = Permissions.SendMessages,
        ["MESSAGE_TTS"] = Permissions.SendTtsMessages,
        ["MESSAGE_MANAGE"] = Permissions.ManageMessages,
        ["MESSAGE_EMBED_LINKS"] = Permissions.EmbedLinks,
        ["MESSAGE_ATTACH_FILES"] = Permissions.AttachFiles,
        ["MESSAGE_HISTORY"] = Permissions.ReadMessageHistory,
        ["MESSAGE_MENTION_EVERYONE"] = Permissions.MentionEveryone,
        ["MESSAGE_EXT_EMOJI"] = Permissions.UseExternalEmojis,
        ["VOICE_CONNECT"] = Permissions.Connect,
        ["VOICE_SPEAK"] = Permissions.Speak,
        ["VOICE_MUTE_OTHERS"] = Permissions.MuteUsers,
        ["VOICE_DEAF_OTHERS"] = Permissions.DeafenUsers,
        ["VOICE_MOVE_OTHERS"] = Permissions.MoveUsers,
        ["VOICE_USE_VAD"] = Permissions.UseVoiceActivityDetection,
        ["NICKNAME_CHANGE"] = Permissions.ChangeNickname,
        ["NICKNAME_MANAGE"] = Permissions.ManageNicknames,
        ["MANAGE_PERMISSIONS"] = Permissions.ManageRoles,
        ["MANAGE_ROLES"] = Permissions.ManageRoles,
        ["MANAGE_WEBHOOKS"] = Permissions.ManageWebhooks,
        ["MANAGE_EMOJIS_AND_STICKERS"] = Permissions.ManageGuildExpressions,
        ["MANAGE_EXPRESSIONS"] = Permissions.ManageGuildExpressions,
        ["USE_APPLICATION_COMMANDS"] = Permissions.UseApplicationCommands,
        ["REQUEST_TO_SPEAK"] = Permissions.RequestToSpeak,
        ["MANAGE_EVENTS"] = Permissions.ManageEvents,
        ["MANAGE_THREADS"] = Permissions.ManageThreads,
        ["CREATE_PUBLIC_THREADS"] = Permissions.CreatePublicThreads,
        ["CREATE_PRIVATE_THREADS"] = Permissions.CreatePrivateThreads,
        ["MESSAGE_EXT_STICKER"] = Permissions.UseExternalStickers,
        ["MESSAGE_SEND_IN_THREADS"] = Permissions.SendMessagesInThreads,
        ["MODERATE_MEMBERS"] = Permissions.ModerateUsers,
        ["ADMINISTRATOR"] = Permissions.Administrator,
    };

    /// <summary>Parses a raw bitfield (decimal digits) given as a string, because 64-bit values do not survive JSON numbers.</summary>
    /// <param name="raw">A permission bitfield as decimal text.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The permissions, or null when none were given.</returns>
    public static Permissions? ParseRaw(string? raw, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return ulong.TryParse(raw.AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? (Permissions)value
            : throw new McpException($"{parameterName} must be a permission bitfield written as decimal digits, got '{raw}'.");
    }

    /// <summary>Parses a comma-separated list of permission names.</summary>
    /// <param name="csv">Comma-separated permission names.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The combined permissions, or null when none were given.</returns>
    public static Permissions? ParseNames(string? csv, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return null;
        }

        // Walks the text in place: splitting it would allocate an array and a string per name on every call.
        Permissions result = 0;
        var rest = csv.AsSpan();
        while (!rest.IsEmpty)
        {
            var comma = rest.IndexOf(',');
            var token = (comma < 0 ? rest : rest[..comma]).Trim();
            rest = comma < 0 ? default : rest[(comma + 1)..];
            if (!token.IsEmpty)
            {
                result |= Resolve(token, parameterName);
            }
        }

        return result;
    }

    /// <summary>Combines a raw bitfield and a list of names; null when neither was given.</summary>
    /// <param name="raw">A permission bitfield as decimal text.</param>
    /// <param name="rawName">The parameter name of <paramref name="raw"/> for error messages.</param>
    /// <param name="names">Comma-separated permission names.</param>
    /// <param name="namesName">The parameter name of <paramref name="names"/> for error messages.</param>
    /// <returns>The permissions from both inputs combined, or null when neither was given.</returns>
    public static Permissions? Combine(string? raw, string rawName, string? names, string namesName)
    {
        var a = ParseRaw(raw, rawName);
        var b = ParseNames(names, namesName);
        return a is null && b is null ? null : (a ?? 0) | (b ?? 0);
    }

    private static readonly Lazy<FrozenDictionary<string, Permissions>> s_byCompactName = new(BuildLookup);

    /// <summary>Finds the permission a name stands for, ignoring case, spaces and underscores.</summary>
    /// <param name="token">The name.</param>
    /// <param name="parameterName">The tool parameter name for error messages.</param>
    /// <returns>The permission.</returns>
    private static Permissions Resolve(ReadOnlySpan<char> token, string parameterName)
    {
        // Spaces and underscores do not matter: "VIEW_CHANNEL", "View Channels" and "ViewChannel" all find the same entry.
        // The lookup works on a span in a stack buffer, so a known name costs no allocation.
        Span<char> compact = stackalloc char[MaxNameLength];
        var length = 0;
        foreach (var c in token)
        {
            if (c is '_' or ' ')
            {
                continue;
            }

            if (length == compact.Length)
            {
                length = -1;
                break;
            }

            compact[length++] = c;
        }

        if (length >= 0 && s_byCompactName.Value.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(compact[..length], out var found))
        {
            return found;
        }

        throw new McpException($"{parameterName}: '{token}' is not a known permission name. Examples: VIEW_CHANNEL, MESSAGE_SEND, MANAGE_MESSAGES, VOICE_CONNECT.");
    }

    private const int MaxNameLength = 64;

    /// <summary>The name without underscores and spaces.</summary>
    /// <param name="value">The name.</param>
    /// <returns>The compacted name.</returns>
    private static string Compact(string value)
        => value.AsSpan().IndexOfAny('_', ' ') < 0 ? value : value.Replace("_", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);

    /// <summary>Every accepted spelling, built once: NetCord names first, then portal labels, then the upper-case Discord-style aliases (which win).</summary>
    /// <returns>Every accepted spelling mapped to its permission.</returns>
    private static FrozenDictionary<string, Permissions> BuildLookup()
    {
        Dictionary<string, Permissions> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (var flag in Enum.GetValues<Permissions>())
        {
            if (flag != 0 && Enum.GetName(flag) is { } name)
            {
                map[name] = flag;
            }
        }

        foreach (var flag in Enum.GetValues<Permissions>())
        {
            if (PermissionCatalog.Labels(flag) is [var label])
            {
                map[Compact(label)] = flag;
            }
        }

        foreach (var (alias, flag) in s_aliases)
        {
            map[Compact(alias)] = flag;
        }

        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
