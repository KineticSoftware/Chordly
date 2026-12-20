using Chordly.Hosting.Settings;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Chordly.Common;

/// <summary>Applies the default-guild fallback (<c>CHORDLY_DISCORD_GUILD_ID</c>) in one place.</summary>
public sealed class GuildResolver(IOptions<ChordlyOptions> options)
{
    /// <summary>True when a default server is configured (and returns it).</summary>
    /// <param name="guildId">Receives the default server ID.</param>
    /// <returns>True when a default server is configured.</returns>
    public bool TryResolve(out ulong guildId) => SnowflakeParser.TryParse(options.Value.DefaultGuildId, out guildId);

    /// <summary>The server a tool acts on: the one it was given, or else the configured default.</summary>
    /// <param name="guildId">The server ID text a tool was given, or null.</param>
    /// <returns>The server ID.</returns>
    public ulong Resolve(string? guildId)
    {
        if (!string.IsNullOrWhiteSpace(guildId))
        {
            return SnowflakeParser.Require(guildId, "guildId");
        }

        if (SnowflakeParser.TryParse(options.Value.DefaultGuildId, out var defaultId))
        {
            return defaultId;
        }

        throw new McpException("guildId is required because no default server is configured (set CHORDLY_DISCORD_GUILD_ID).");
    }
}
