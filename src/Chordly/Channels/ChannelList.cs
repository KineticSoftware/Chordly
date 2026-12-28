using System.Buffers;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>
/// The text of <c>list_channels</c>, read in place from Discord's answer. As objects a full server's list takes over a megabyte, most
/// of it permission overwrites, which the list does not show.
/// </summary>
internal static class ChannelList
{
    /// <summary>Lists a server's channels in position order.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="label">Only channels with this <see cref="ChannelTypes.Label"/>, or null.</param>
    /// <param name="category">Only channels in this category, or null. It must be one of the server's categories.</param>
    /// <param name="nameContains">Only channels whose name contains this, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The list, or why it is empty.</returns>
    public static async Task<string> ReadAsync(
        RestClient rest, GuildId guild, string? label, ChannelId? category, string? nameContains, CancellationToken cancellationToken)
    {
        using var channels = await RawRest.GetGuildListAsync(rest, $"/guilds/{guild}/channels", guild, cancellationToken);
        return Describe(channels.Root, guild, label, category, nameContains);
    }

    /// <summary>Writes the channels that pass the filters.</summary>
    /// <param name="channels">All the server's channels, as Discord sent them.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="label">Only channels with this <see cref="ChannelTypes.Label"/>, or null.</param>
    /// <param name="category">Only channels in this category, or null. It must be one of the server's categories.</param>
    /// <param name="nameContains">Only channels whose name contains this, or null.</param>
    /// <returns>The list, or why it is empty.</returns>
    internal static string Describe(JsonElement channels, GuildId guild, string? label, ChannelId? category, string? nameContains)
    {
        var total = channels.GetArrayLength();
        var matches = ArrayPool<(long Order, JsonElement Channel)>.Shared.Rent(total);
        try
        {
            var count = 0;
            var index = 0;
            var categoryFound = false;
            foreach (var channel in channels.EnumerateArray())
            {
                var type = TypeOf(channel);
                categoryFound |= type == ChannelType.CategoryChannel && IdOf(channel) == category;
                if ((label is null || ChannelTypes.Label(type) == label)
                    && (category is null || CategoryOf(channel, type) == category)
                    && (nameContains is null || channel.Field("name"u8).ContainsText(nameContains)))
                {
                    // High half: the position; low half: the place in Discord's list, which settles ties. Channels in different
                    // categories share positions.
                    matches[count++] = (((long)PositionOf(channel) << 32) | (uint)index, channel);
                }

                index++;
            }

            if (category is { } wanted && !categoryFound)
            {
                throw new McpException($"Category {wanted} was not found in server {guild}.");
            }

            if (count == 0)
            {
                return total == 0 ? "The server has no channels." : "No channels match.";
            }

            var found = matches.AsSpan(0, count);
            found.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            return Build(found);
        }
        finally
        {
            // Cleared, because each element holds on to the whole answer.
            ArrayPool<(long Order, JsonElement Channel)>.Shared.Return(matches, clearArray: true);
        }
    }

    /// <summary>Writes the heading, then one line for each channel.</summary>
    /// <param name="channels">The channels, in order.</param>
    /// <returns>The text.</returns>
    private static string Build(ReadOnlySpan<(long Order, JsonElement Channel)> channels)
    {
        var sb = StringBuilders.Rent();
        sb.Append("Retrieved ").Append(channels.Length).Append(" channels:");
        foreach (var (_, channel) in channels)
        {
            sb.Append("\n- ").Append(ChannelTypes.Label(TypeOf(channel))).Append(" channel: ");
            channel.Field("name"u8).AppendTextTo(sb);
            sb.Append(" (ID: ").Append(IdOf(channel).Value).Append(')');
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>A channel's ID.</summary>
    /// <param name="channel">The channel as Discord sent it.</param>
    /// <returns>The ID.</returns>
    private static ChannelId IdOf(JsonElement channel) => new(channel.GetProperty("id"u8).GetId());

    /// <summary>A channel's type.</summary>
    /// <param name="channel">The channel as Discord sent it.</param>
    /// <returns>The type.</returns>
    private static ChannelType TypeOf(JsonElement channel) => (ChannelType)channel.GetProperty("type"u8).GetInt32();

    /// <summary>Where a channel stands in the list; one without a position comes first.</summary>
    /// <param name="channel">The channel as Discord sent it.</param>
    /// <returns>The position.</returns>
    private static int PositionOf(JsonElement channel)
        => channel.Field("position"u8) is var position && position.HasValue() ? position.GetInt32() : int.MinValue;

    /// <summary>The category a channel is in. Categories and the types without a name of their own are in none.</summary>
    /// <param name="channel">The channel as Discord sent it.</param>
    /// <param name="type">Its type.</param>
    /// <returns>ID of the category, or null.</returns>
    private static ChannelId? CategoryOf(JsonElement channel, ChannelType type)
        => type != ChannelType.CategoryChannel && ChannelTypes.Label(type) != ChannelTypes.Other
            && channel.Field("parent_id"u8) is var parent && parent.HasValue()
            ? new ChannelId(parent.GetId())
            : null;
}
