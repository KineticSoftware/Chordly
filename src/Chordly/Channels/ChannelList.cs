using System.Buffers;
using System.Text;
using System.Text.Json;
using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;
using Place = (long CategoryPosition, ulong CategoryId, int Group, int Position, ulong Id);

namespace Chordly.Channels;

/// <summary>
/// The text of <c>list_channels</c>, read in place from Discord's answer. As objects a full server's list takes over a megabyte, most
/// of it permission overwrites, which the list does not show.
/// </summary>
internal static class ChannelList
{
    /// <summary>Lists a server's channels in the order of Discord's sidebar.</summary>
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

    /// <summary>
    /// Writes the channels that pass the filters, in the order of Discord's sidebar: first those in no category, then those whose
    /// category the list does not hold, one category after another, then each category followed by its channels. Within each of these,
    /// voice and stage channels come after the others, and position, then ID, settles the rest.
    /// </summary>
    /// <param name="channels">All the server's channels, as Discord sent them.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="label">Only channels with this <see cref="ChannelTypes.Label"/>, or null.</param>
    /// <param name="category">Only channels in this category, or null. It must be one of the server's categories.</param>
    /// <param name="nameContains">Only channels whose name contains this, or null.</param>
    /// <returns>The list, or why it is empty.</returns>
    internal static string Describe(JsonElement channels, GuildId guild, string? label, ChannelId? category, string? nameContains)
    {
        var total = channels.GetArrayLength();
        var categories = ArrayPool<(ulong Id, int Position)>.Shared.Rent(total);
        var matches = ArrayPool<(Place Place, JsonElement Channel)>.Shared.Rent(total);
        try
        {
            // The categories are read first: a channel's place depends on its category's, which may come after it or be filtered out.
            var known = categories.AsSpan(0, ReadCategories(channels, categories));
            if (category is { } wanted && IndexOf(known, wanted) < 0)
            {
                throw new McpException($"Category {wanted} was not found in server {guild}.");
            }

            var count = 0;
            foreach (var channel in channels.EnumerateArray())
            {
                var type = TypeOf(channel);
                var parent = CategoryOf(channel, type);
                if ((label is null || ChannelTypes.Label(type) == label)
                    && (category is null || parent == category)
                    && (nameContains is null || channel.Field("name"u8).ContainsText(nameContains)))
                {
                    matches[count++] = (PlaceOf(channel, type, parent, known), channel);
                }
            }

            if (count == 0)
            {
                return total == 0 ? "The server has no channels." : "No channels match.";
            }

            var found = matches.AsSpan(0, count);
            found.Sort(static (a, b) => a.Place.CompareTo(b.Place));
            return Build(found);
        }
        finally
        {
            ArrayPool<(ulong Id, int Position)>.Shared.Return(categories);

            // Cleared, because each element holds on to the whole answer.
            ArrayPool<(Place Place, JsonElement Channel)>.Shared.Return(matches, clearArray: true);
        }
    }

    /// <summary>Notes the ID and position of every category.</summary>
    /// <param name="channels">All the server's channels, as Discord sent them.</param>
    /// <param name="categories">Where they are noted; it has room for every channel.</param>
    /// <returns>How many there are.</returns>
    private static int ReadCategories(JsonElement channels, Span<(ulong Id, int Position)> categories)
    {
        var count = 0;
        foreach (var channel in channels.EnumerateArray())
        {
            if (TypeOf(channel) == ChannelType.CategoryChannel)
            {
                categories[count++] = (IdOf(channel).Value, PositionOf(channel));
            }
        }

        return count;
    }

    /// <summary>Where a category is among those noted. A server has few, so they are looked through one by one.</summary>
    /// <param name="categories">The server's categories.</param>
    /// <param name="id">ID of the category.</param>
    /// <returns>Its index, or -1.</returns>
    private static int IndexOf(ReadOnlySpan<(ulong Id, int Position)> categories, ChannelId id)
    {
        for (var i = 0; i < categories.Length; i++)
        {
            if (categories[i].Id == id.Value)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Where a channel stands in the sidebar.</summary>
    /// <param name="channel">The channel as Discord sent it.</param>
    /// <param name="type">Its type.</param>
    /// <param name="parent">The category it says it is in, or null.</param>
    /// <param name="categories">The server's categories.</param>
    /// <returns>A key that sorts in the sidebar's order.</returns>
    private static Place PlaceOf(
        JsonElement channel, ChannelType type, ChannelId? parent, ReadOnlySpan<(ulong Id, int Position)> categories)
    {
        var id = IdOf(channel).Value;
        var position = PositionOf(channel);
        if (type == ChannelType.CategoryChannel)
        {
            // Zero puts a category before everything in it.
            return new(position, id, 0, position, id);
        }

        var group = type is ChannelType.VoiceGuildChannel or ChannelType.StageGuildChannel ? 2 : 1;
        return parent is { } wanted && IndexOf(categories, wanted) is var at and >= 0
            ? new(categories[at].Position, wanted.Value, group, position, id)
            : new(long.MinValue, parent?.Value ?? 0, group, position, id); // Below any category's position, even a missing one.
    }

    /// <summary>Writes the heading, then one line for each channel.</summary>
    /// <param name="channels">The channels, in order.</param>
    /// <returns>The text.</returns>
    private static string Build(ReadOnlySpan<(Place Place, JsonElement Channel)> channels)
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

    /// <summary>The category a channel is in. A category is in none.</summary>
    /// <param name="channel">The channel as Discord sent it.</param>
    /// <param name="type">Its type.</param>
    /// <returns>ID of the category, or null.</returns>
    private static ChannelId? CategoryOf(JsonElement channel, ChannelType type)
        => type != ChannelType.CategoryChannel && channel.Field("parent_id"u8) is var parent && parent.HasValue()
            ? new ChannelId(parent.GetId())
            : null;
}
