using System.ComponentModel;
using System.Globalization;
using Chordly.Access;
using Chordly.Channels;
using Chordly.Common;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Access;

/// <summary>Asks Discord what a member or a role is allowed to do, in the server or in one channel.</summary>
[McpServerToolType]
[ToolGroup("Roles")]
public sealed class PermissionTools(RestClient rest, GuildResolver guilds)
{
    /// <summary>
    /// Work out what a member or a role can do, as Discord itself calculates it from the roles and the channel's permission
    /// overwrites. Give memberId or roleId (one of them), and channelId to include that channel's overwrites
    /// </summary>
    /// <param name="memberId">ID of the member to check (give this or roleId)</param>
    /// <param name="roleId">ID of the role to check (give this or memberId)</param>
    /// <param name="channelId">Channel (or thread) ID: include its permission overwrites. Leave out for the server-wide permissions</param>
    /// <param name="includeImplicit">With channelId: leave out permissions that have no effect there because View Channel or, for voice, Connect is missing (default true; not applied to bots)</param>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_permissions", Title = "Get effective permissions", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions]
    [Description("Work out what a member or a role can do, as Discord itself calculates it from the roles and the channel's permission overwrites. " +
        "Give memberId or roleId (one of them), and channelId to include that channel's overwrites")]
    public async Task<string> GetPermissions(
        [Description("ID of the member to check (give this or roleId)")] string? memberId = null,
        [Description("ID of the role to check (give this or memberId)")] string? roleId = null,
        [Description("Channel (or thread) ID: include its permission overwrites. Leave out for the server-wide permissions")] string? channelId = null,
        [Description("With channelId: leave out permissions that have no effect there because View Channel or, for voice, Connect is missing (default true; not applied to bots)")] bool? includeImplicit = null,
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        var hasMember = !string.IsNullOrWhiteSpace(memberId);
        if (hasMember == !string.IsNullOrWhiteSpace(roleId))
        {
            throw new McpException("Give memberId or roleId, one of them.");
        }

        var subject = SnowflakeParser.Require(hasMember ? memberId : roleId, hasMember ? nameof(memberId) : nameof(roleId));
        var channel = ChannelId.Optional(channelId, nameof(channelId));
        if (channel is null && includeImplicit is not null)
        {
            throw new McpException("includeImplicit applies to a channel; give channelId too.");
        }

        var kind = hasMember ? "member" : "role";
        var bits = await DiscordErrors.RunAsync(async () =>
        {
            if (channel is { } id)
            {
                await ChannelDescriptions.GetInGuildAsync(rest, guild, id, cancellationToken);
            }

            var query = includeImplicit is { } implicitFlag ? $"?implicit={(implicitFlag ? "true" : "false")}" : null;
            var answer = channel is { } inChannel
                ? await RawRest.GetAsync(rest, $"/channels/{inChannel}/permissions/{kind}/{subject}", cancellationToken, query)
                : await RawRest.GetAsync(rest, $"/guilds/{guild}/permissions/{kind}/{subject}", cancellationToken);
            return answer?["permissions"]?.GetValue<string>();
        });

        if (!ulong.TryParse(bits, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            throw new McpException("Discord's answer had no permissions.");
        }

        var where = channel is { } c ? $"channel {c.ToString(CultureInfo.InvariantCulture)}" : "the server";
        return $"Effective permissions of {kind} {subject.ToString(CultureInfo.InvariantCulture)} in {where}: {OverwriteText.Describe((Permissions)value)}";
    }
}
