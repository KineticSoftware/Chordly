using System.Globalization;
using System.Text;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Channels;

/// <summary>Names, lookups and text rendering for guild channels (compact, consistent wording).</summary>
internal static class ChannelDescriptions
{
    /// <summary>Short upper-case type label (TEXT, VOICE, CATEGORY, ...).</summary>
    /// <param name="channel">The channel to name the type of.</param>
    /// <returns>The upper-case type name, such as <c>VOICE</c> or <c>THREAD</c>.</returns>
    public static string TypeName(IGuildChannel channel) => channel switch
    {
        GuildThread => "THREAD",
        CategoryGuildChannel => "CATEGORY",
        StageGuildChannel => "STAGE",
        VoiceGuildChannel => "VOICE",
        AnnouncementGuildChannel => "NEWS",
        MediaForumGuildChannel => "MEDIA",
        ForumGuildChannel => "FORUM",
        TextGuildChannel => "TEXT",
        _ => "OTHER",
    };

    /// <summary>The channel's ID.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The ID.</returns>
    public static ChannelId IdOf(IGuildChannel channel) => new(channel.Id);

    /// <summary>The ID of the category the channel is in, when it has one.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The category ID, or null.</returns>
    public static ChannelId? ParentIdOf(IGuildChannel channel) => channel switch
    {
        TextGuildChannel text => Parent(text.ParentId),
        ForumGuildChannel forum => Parent(forum.ParentId),
        ObfuscatedGuildChannel obfuscated => Parent(obfuscated.ParentId),
        _ => null,
    };

    /// <summary>A parent ID as Discord gave it.</summary>
    /// <param name="parent">The number, or null when the channel is in no category.</param>
    /// <returns>The category ID, or null.</returns>
    private static ChannelId? Parent(ulong? parent) => parent is { } id ? new ChannelId(id) : null;

    /// <summary>One list line describing a channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The line.</returns>
    public static string Line(IGuildChannel channel)
    {
        StringBuilder sb = new();
        AppendLine(sb, channel);
        return sb.ToString();
    }

    /// <summary>Adds one list line for a channel to <paramref name="sb"/>.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="channel">The channel to describe.</param>
    public static void AppendLine(StringBuilder sb, IGuildChannel channel)
        => sb.Append("- ").Append(TypeName(channel)).Append(" channel: ").Append(channel.Name).Append(" (ID: ").Append(IdOf(channel).Value).Append(')');

    /// <summary>The text of <c>list_channels</c>: every channel in position order.</summary>
    /// <param name="channels">The channels to list.</param>
    /// <returns>The "Retrieved N channels" text.</returns>
    public static string List(IReadOnlyList<IGuildChannel> channels)
        => ListText.Build("channels", channels.Count, ListText.Ordered(channels, static c => c.Position ?? int.MinValue), AppendLine);

    /// <summary>The text of <c>list_channels</c> once its filters are applied.</summary>
    /// <param name="channels">All the server's channels.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="typeName">Only channels with this <see cref="TypeName"/>, or null.</param>
    /// <param name="categoryId">Only channels in this category, or null. It must be one of the server's categories.</param>
    /// <param name="nameContains">Only channels whose name contains this, or null.</param>
    /// <returns>The list, or why it is empty.</returns>
    public static string Filtered(IReadOnlyList<IGuildChannel> channels, GuildId guildId, string? typeName, ChannelId? categoryId, string? nameContains)
    {
        if (categoryId is { } category && channels.OfType<CategoryGuildChannel>().All(c => c.Id != category.Value))
        {
            throw new McpException($"Category {category} was not found in server {guildId}.");
        }

        List<IGuildChannel> matches = [.. channels.Where(c =>
            (typeName is null || TypeName(c) == typeName)
            && (categoryId is null || ParentIdOf(c) == categoryId)
            && (nameContains is null || c.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase)))];

        return matches.Count == 0
            ? (channels.Count == 0 ? "The server has no channels." : "No channels match.")
            : List(matches);
    }

    /// <summary>What <c>save_channel</c> says after creating.</summary>
    /// <param name="channel">The channel that was created.</param>
    /// <param name="kind">The kind that was asked for.</param>
    /// <returns>The text.</returns>
    public static string Created(IGuildChannel channel, ChannelType kind)
        => kind == ChannelType.CategoryChannel
            ? $"Created new category: {channel.Name} (ID: {channel.Id.ToString(CultureInfo.InvariantCulture)})"
            : ChannelOps.CreatedLine(TypeName(channel).ToLowerInvariant() + " channel", channel);

    /// <summary>What <c>save_channel</c> says after editing.</summary>
    /// <param name="existing">The channel as it was.</param>
    /// <param name="newName">Its name now.</param>
    /// <param name="channelId">ID of the channel.</param>
    /// <returns>The text.</returns>
    public static string Updated(IGuildChannel existing, string newName, ChannelId channelId)
        => $"Updated {TypeName(existing).ToLowerInvariant()} channel: {newName} (ID: {channelId.ToString(CultureInfo.InvariantCulture)})";

    /// <summary>What <c>delete_channel</c> says.</summary>
    /// <param name="deleted">The channel that was deleted.</param>
    /// <returns>The text.</returns>
    public static string Deleted(IGuildChannel deleted)
        => deleted is CategoryGuildChannel
            ? $"Deleted category: {deleted.Name}"
            : $"Deleted {TypeName(deleted)} channel: {deleted.Name}";

    /// <summary>Fetches a channel and checks it belongs to <paramref name="guildId"/>.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">The server the channel must belong to.</param>
    /// <param name="channelId">ID of the channel to fetch.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The channel.</returns>
    public static async Task<IGuildChannel> GetInGuildAsync(RestClient rest, GuildId guildId, ChannelId channelId, CancellationToken cancellationToken)
    {
        var channel = await rest.GetChannelAsync(channelId.Value, cancellationToken: cancellationToken);
        return channel is IGuildChannel guildChannel && guildChannel.GuildId == guildId.Value
            ? guildChannel
            : throw new McpException($"Channel {channelId} was not found in server {guildId}.");
    }

    /// <summary>Fetches a channel, checks it belongs to the server and is a category.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">The server the category must belong to.</param>
    /// <param name="categoryId">ID of the category.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The category.</returns>
    public static async Task<CategoryGuildChannel> GetCategoryAsync(RestClient rest, GuildId guildId, ChannelId categoryId, CancellationToken cancellationToken)
        => await GetInGuildAsync(rest, guildId, categoryId, cancellationToken) is CategoryGuildChannel category
            ? category
            : throw new McpException($"Channel {categoryId} is not a category.");

    /// <summary>Adds the detailed description of one channel, as <c>get_channel</c> shows it.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="channel">The channel to describe.</param>
    public static void AppendInfo(StringBuilder sb, IGuildChannel channel)
    {
        sb.Append(CultureInfo.InvariantCulture, $"Type: {TypeName(channel)}\nName: {channel.Name}\nID: {IdOf(channel)}\n");

        switch (channel)
        {
            case GuildThread thread:
                sb.Append(CultureInfo.InvariantCulture, $"Owner ID: {thread.OwnerId}\nArchived: {thread.Metadata.Archived}\nLocked: {thread.Metadata.Locked}\n");
                sb.Append(CultureInfo.InvariantCulture, $"Messages: {thread.MessageCount}\nMembers: {thread.UserCount}\n");
                if (thread is PublicGuildThread { AppliedTags: { Count: > 0 } tags })
                {
                    sb.Append("Tags: ").AppendJoin(", ", tags).Append('\n');
                }

                break;
            case IVoiceGuildChannel voice:
                sb.Append(CultureInfo.InvariantCulture, $"Bitrate: {voice.Bitrate}\nUser Limit: {voice.UserLimit}\nVideo quality: {voice.VideoQualityMode}\n");
                if (channel is StageGuildChannel stage)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"Topic: {stage.Topic ?? "none"}\nNSFW: {stage.Nsfw}\nSlowmode: {stage.Slowmode}s\n");
                }

                break;
            case ForumGuildChannel forum:
                sb.Append(CultureInfo.InvariantCulture, $"Topic: {forum.Topic ?? "none"}\nNSFW: {forum.Nsfw}\nSlowmode: {forum.Slowmode}s\n");
                sb.Append(CultureInfo.InvariantCulture, $"Default sort: {forum.DefaultSortOrder?.ToString() ?? "default"}\nDefault layout: {forum.DefaultForumLayout}\n");
                sb.Append(CultureInfo.InvariantCulture, $"Default reaction emoji: {DefaultEmoji(forum)}\nDefault thread slowmode: {forum.DefaultThreadSlowmode}s\n");
                sb.Append(CultureInfo.InvariantCulture, $"Post needs a tag: {(forum.Flags.HasFlag(ChannelFlags.RequireTag) ? "yes" : "no")}\n");
                break;
            case TextGuildChannel text:
                sb.Append(CultureInfo.InvariantCulture, $"Topic: {text.Topic ?? "none"}\nNSFW: {text.Nsfw}\nSlowmode: {text.Slowmode}s\n");
                sb.Append(CultureInfo.InvariantCulture, $"Default thread slowmode: {text.DefaultThreadSlowmode}s\nDefault auto-archive: {ArchiveText(text.DefaultAutoArchiveDuration)}\n");
                break;
        }

        sb.Append(CultureInfo.InvariantCulture, $"Position: {channel.Position?.ToString(CultureInfo.InvariantCulture) ?? "n/a"}\n");

        if (ParentIdOf(channel) is { } parent)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{(channel is GuildThread ? "Parent channel ID" : "Category ID")}: {parent}\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"Created: {channel.CreatedAt:yyyy-MM-dd}");
        if (channel is GuildThread t)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nJump URL: https://discord.com/channels/{channel.GuildId}/{t.Id}");
        }
    }

    /// <summary>The emoji a forum offers for reacting to a post.</summary>
    /// <param name="forum">The forum.</param>
    /// <returns>The emoji, <c>name:id</c> for a custom one, or "none".</returns>
    private static string DefaultEmoji(ForumGuildChannel forum)
        => forum.DefaultReactionEmoji switch
        {
            { EmojiId: { } id } reaction => $"{reaction.EmojiName ?? "emoji"}:{id.ToString(CultureInfo.InvariantCulture)}",
            { EmojiName: { } name } => name,
            _ => "none",
        };

    /// <summary>How soon threads archive themselves, in words.</summary>
    /// <param name="duration">The duration, or null when the channel has none.</param>
    /// <returns>For example <c>1440 minutes</c>, or "default".</returns>
    private static string ArchiveText(ThreadArchiveDuration? duration)
        => duration is { } value ? $"{((int)value).ToString(CultureInfo.InvariantCulture)} minutes" : "default";

    /// <summary>Adds the tags of a forum, one per line, or "(none)".</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="forum">The forum channel whose tags are listed.</param>
    public static void AppendTagLines(StringBuilder sb, ForumGuildChannel forum)
    {
        if (forum.AvailableTags.Count == 0)
        {
            sb.Append("  (none)");
            return;
        }

        for (var i = 0; i < forum.AvailableTags.Count; i++)
        {
            var tag = forum.AvailableTags[i];
            sb.Append(i == 0 ? "  - " : "\n  - ").Append(tag.Name).Append(" (ID: ").Append(tag.Id).Append(')');
            if (tag.Moderated)
            {
                sb.Append(" [moderators only]");
            }

            if (!string.IsNullOrEmpty(tag.EmojiName))
            {
                sb.Append(' ').Append(tag.EmojiName);
            }
        }
    }
}
