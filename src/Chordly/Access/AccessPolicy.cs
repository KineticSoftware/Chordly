using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Chordly.Common;
using Chordly.Configuration;

namespace Chordly.Access;

/// <summary>Where the operator lets the bot act: which servers, and whether it may use direct messages (R-115, R-116).</summary>
public sealed class AccessPolicy
{
    private readonly FrozenSet<ulong>? _servers;

    private readonly FrozenSet<ulong>? _directUsers;

    private readonly bool _direct;

    private AccessPolicy(FrozenSet<ulong>? servers, bool direct, FrozenSet<ulong>? directUsers)
    {
        _servers = servers;
        _direct = direct;
        _directUsers = directUsers;
    }

    /// <summary>The servers on the list; empty when there is no list.</summary>
    internal IReadOnlyCollection<ulong> ListedServers => (IReadOnlyCollection<ulong>?)_servers ?? [];

    /// <summary>True when only some servers are allowed.</summary>
    public bool LimitsServers => _servers is not null;

    /// <summary>True when anything at all is limited; otherwise requests need no checking.</summary>
    public bool Restricts => LimitsServers || !_direct || _directUsers is not null;

    /// <summary>Whether the bot may act in a server.</summary>
    /// <param name="guildId">The server.</param>
    /// <returns>True when no server list is set or the server is on it.</returns>
    public bool AllowsServer(ulong guildId) => _servers is null || _servers.Contains(guildId);

    /// <summary>Whether the bot may use the direct messages of a user.</summary>
    /// <param name="userId">The other user, or null when there is not exactly one (a group).</param>
    /// <returns>True when direct messages are on, and the user is listed if there is a list.</returns>
    public bool AllowsDirectMessage(ulong? userId) => _direct && (_directUsers is null || (userId is { } id && _directUsers.Contains(id)));

    /// <summary>The limits in words, for the start-up summary.</summary>
    /// <returns>The text, or null when nothing is limited.</returns>
    public string? Describe()
    {
        if (!Restricts)
        {
            return null;
        }

        var servers = _servers is null ? "any server" : $"only server(s) {string.Join(", ", _servers)}";
        var direct = !_direct ? "off" : _directUsers is null ? "on" : $"only with user(s) {string.Join(", ", _directUsers)}";
        return $"{servers}; direct messages {direct}";
    }

    /// <summary>Reads the limits from the settings.</summary>
    /// <param name="options">The server's settings.</param>
    /// <param name="policy">The limits, when the settings are valid.</param>
    /// <param name="problem">What is wrong, when they are not.</param>
    /// <returns>True when the settings are valid.</returns>
    public static bool TryCreate(ChordlyOptions options, [NotNullWhen(true)] out AccessPolicy? policy, [NotNullWhen(false)] out string? problem)
    {
        policy = null;
        problem = null;

        FrozenSet<ulong>? servers = null;
        if (!string.IsNullOrWhiteSpace(options.AllowedGuildIds))
        {
            servers = ParseIds(options.AllowedGuildIds);
            if (servers is null)
            {
                problem = "CHORDLY_ALLOWED_GUILD_IDS must be one or more server IDs separated by commas.";
                return false;
            }

            if (SnowflakeParser.TryParse(options.DefaultGuildId, out var defaultGuild) && !servers.Contains(defaultGuild))
            {
                problem = "CHORDLY_DISCORD_GUILD_ID is not one of CHORDLY_ALLOWED_GUILD_IDS. Add it to the list or change the default server.";
                return false;
            }
        }

        // Unset: direct messages are on, except that a server list turns them off, because they are outside every server.
        var direct = servers is null;
        FrozenSet<ulong>? users = null;
        if (options.DirectMessages is { } text && !string.IsNullOrWhiteSpace(text))
        {
            if (bool.TryParse(text.Trim(), out var on))
            {
                direct = on;
            }
            else if (ParseIds(text) is { } listed)
            {
                direct = true;
                users = listed;
            }
            else
            {
                problem = "CHORDLY_DIRECT_MESSAGES must be true, false, or one or more user IDs separated by commas.";
                return false;
            }
        }

        policy = new AccessPolicy(servers, direct, users);
        return true;
    }

    /// <summary>Reads a comma-separated list of IDs.</summary>
    /// <param name="text">The setting.</param>
    /// <returns>The IDs, or null when a part is not an ID or there are none.</returns>
    private static FrozenSet<ulong>? ParseIds(string text)
    {
        var ids = new HashSet<ulong>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!SnowflakeParser.TryParse(part, out var id))
            {
                return null;
            }

            ids.Add(id);
        }

        return ids.Count == 0 ? null : ids.ToFrozenSet();
    }
}
