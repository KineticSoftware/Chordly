using System.ComponentModel;
using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>One entry of <c>reorder_channels</c>.</summary>
public sealed record ChannelMove(
    [property: Description("Channel or category ID")] string ChannelId,
    [property: Description("New position in the channel list")] int? Position = null,
    [property: Description("Category to move the channel into")] string? ParentId = null,
    [property: Description("When moving into a category, take over its permissions")] bool? LockPermissions = null)
{
    private const int MaxMoves = 100;

    /// <summary>Turns the moves the tool was given into Discord's positions, refusing an empty or oversized list and a bad entry.</summary>
    /// <param name="moves">The moves.</param>
    /// <returns>The positions to send.</returns>
    internal static GuildChannelPositionProperties[] ToPositions(ChannelMove[] moves)
    {
        if (moves is not { Length: > 0 and <= MaxMoves })
        {
            throw new McpException($"moves must list 1 to {MaxMoves} channels.");
        }

        var positions = new GuildChannelPositionProperties[moves.Length];
        for (var i = 0; i < moves.Length; i++)
        {
            positions[i] = (moves[i] ?? throw new McpException($"moves[{i}] is empty.")).ToPosition(i);
        }

        return positions;
    }

    /// <summary>Refuses a move of a channel the server does not have, before anything is moved.</summary>
    /// <param name="positions">The positions to send.</param>
    /// <param name="channels">The server's channels.</param>
    /// <param name="guildId">ID of the server.</param>
    internal static void RequireInGuild(GuildChannelPositionProperties[] positions, IReadOnlyList<IGuildChannel> channels, GuildId guildId)
    {
        var known = channels.Select(c => c.Id).ToHashSet();
        foreach (var position in positions)
        {
            if (!known.Contains(position.Id))
            {
                throw new McpException($"Channel {position.Id} was not found in server {guildId}.");
            }
        }
    }

    /// <summary>Checks one move and turns it into Discord's form.</summary>
    /// <param name="index">Its place in the list, named in error messages.</param>
    /// <returns>The position.</returns>
    private GuildChannelPositionProperties ToPosition(int index)
    {
        ToolArguments.OptionalRange(Position, 0, int.MaxValue, $"moves[{index}].position");
        if (Position is null && string.IsNullOrWhiteSpace(ParentId))
        {
            throw new McpException($"moves[{index}] needs a position, a parentId or both.");
        }

        return new GuildChannelPositionProperties(SnowflakeParser.Require(ChannelId, $"moves[{index}].channelId"))
        {
            Position = Position,
            ParentId = SnowflakeParser.Optional(ParentId, $"moves[{index}].parentId"),
            LockPermissions = LockPermissions,
        };
    }
}
