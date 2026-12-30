using Chordly.Common;
using Chordly.Messages;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>What <c>create_thread</c> was given, checked as far as it can be before the parent channel is known.</summary>
/// <param name="Title">The thread or post title, trimmed.</param>
/// <param name="Content">A forum post's first message, or null.</param>
/// <param name="Message">The message to start the thread from, or null.</param>
/// <param name="Archive">The auto-archive time, or null.</param>
/// <param name="Tags">A forum post's tags, or null.</param>
/// <param name="Kind">Public or private, for a standalone thread.</param>
/// <param name="Invitable">Whether members can add others to a private thread.</param>
/// <param name="Slowmode">Slowmode in seconds, or null.</param>
internal sealed record NewThread(
    string Title,
    string? Content,
    MessageId? Message,
    ThreadArchiveDuration? Archive,
    List<ulong>? Tags,
    ChannelType Kind,
    bool? Invitable,
    int? Slowmode)
{
    private const int MaxTitleLength = 100;

    /// <summary>Checks the arguments of <c>create_thread</c>.</summary>
    /// <param name="name">The title.</param>
    /// <param name="content">A forum post's first message, or null.</param>
    /// <param name="messageId">The message to start from, or null.</param>
    /// <param name="slowmode">Slowmode in seconds, or null.</param>
    /// <param name="autoArchiveMinutes">The auto-archive time, or null.</param>
    /// <param name="tagIds">Comma-separated tag IDs, or null.</param>
    /// <param name="visibility">public or private; null means public.</param>
    /// <param name="invitable">Whether members can add others, or null.</param>
    /// <returns>The checked values.</returns>
    public static NewThread Read(
        string name, string? content, string? messageId, int? slowmode, int? autoArchiveMinutes, string? tagIds, string? visibility, bool? invitable)
    {
        ToolArguments.RequireText(name, nameof(name));
        var title = name.Trim();
        if (title.Length > MaxTitleLength)
        {
            throw new McpException($"name is {title.Length} characters; Discord allows at most {MaxTitleLength}.");
        }

        var message = MessageId.Optional(messageId, nameof(messageId));
        ToolArguments.OptionalRange(slowmode, 0, 21600, nameof(slowmode));
        var archive = autoArchiveMinutes is { } minutes ? ParseArchive(minutes) : (ThreadArchiveDuration?)null;
        var tags = tagIds is null ? null : ForumTagInput.ParseIds(tagIds);
        var kind = (visibility ?? "public").Trim().ToLowerInvariant() switch
        {
            "public" => ChannelType.PublicGuildThread,
            "private" => ChannelType.PrivateGuildThread,
            _ => throw new McpException("visibility must be 'public' or 'private'."),
        };
        if (message is not null && kind == ChannelType.PrivateGuildThread)
        {
            throw new McpException("A thread started from a message is always public; leave visibility or messageId out.");
        }

        if (content is not null)
        {
            ToolArguments.RequireMessageLength(content, nameof(content));
        }

        return new NewThread(title, content, message, archive, tags, kind, invitable, slowmode);
    }

    /// <summary>Creates a post in a forum, or a thread in a text channel, refusing what the parent channel cannot take.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="channelId">ID of the parent channel.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The thread Discord created.</returns>
    public async Task<GuildThread> CreateAsync(RestClient rest, GuildId guildId, ChannelId channelId, string? reason, CancellationToken cancellationToken)
    {
        var parent = await ChannelDescriptions.GetInGuildAsync(rest, guildId, channelId, cancellationToken);
        if (parent is ForumGuildChannel forum)
        {
            return await CreatePostAsync(rest, forum, reason, cancellationToken);
        }

        if (parent is not TextGuildChannel or IVoiceGuildChannel or GuildThread)
        {
            throw new McpException($"Channel {channelId} ({ChannelDescriptions.TypeName(parent)}) cannot contain threads.");
        }

        if (Content is not null || Tags is not null)
        {
            throw new McpException("content and tagIds only apply to a forum or media channel.");
        }

        var kind = Kind;
        if (parent is AnnouncementGuildChannel && Message is null)
        {
            // Threads there have a type of their own, and none is private (finding F-058).
            kind = Kind == ChannelType.PublicGuildThread
                ? ChannelType.AnnouncementGuildThread
                : throw new McpException("An announcement channel has no private threads; leave visibility out or use a text channel.");
        }

        return Message is { } from
            ? await rest.CreateGuildThreadAsync(channelId.Value, from.Value, new GuildThreadFromMessageProperties(Title) { AutoArchiveDuration = Archive, Slowmode = Slowmode }, ToolArguments.Reason(reason), cancellationToken)
            : await rest.CreateGuildThreadAsync(channelId.Value, new GuildThreadProperties(Title) { ChannelType = kind, AutoArchiveDuration = Archive, Slowmode = Slowmode, Invitable = Invitable }, ToolArguments.Reason(reason), cancellationToken);
    }

    /// <summary>Checks the auto-archive time is one Discord allows.</summary>
    /// <param name="minutes">60, 1440, 4320 or 10080.</param>
    /// <returns>The matching duration.</returns>
    private static ThreadArchiveDuration ParseArchive(int minutes) => minutes switch
    {
        60 => ThreadArchiveDuration.OneHour,
        1440 => ThreadArchiveDuration.OneDay,
        4320 => ThreadArchiveDuration.ThreeDays,
        10080 => ThreadArchiveDuration.OneWeek,
        _ => throw new McpException("autoArchiveMinutes must be 60, 1440, 4320 or 10080."),
    };

    /// <summary>Creates a forum or media post.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="forum">The forum.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The post Discord created.</returns>
    private async Task<GuildThread> CreatePostAsync(RestClient rest, ForumGuildChannel forum, string? reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Content))
        {
            throw new McpException("content is required: a forum or media post starts with a message.");
        }

        if (Message is not null)
        {
            throw new McpException("messageId only applies to text and announcement channels.");
        }

        if (Tags is { Count: > 0 })
        {
            ForumTagInput.RequireKnown(forum, Tags);
        }

        return await rest.CreateForumGuildThreadAsync(
            forum.Id,
            new ForumGuildThreadProperties(Title, new ForumGuildThreadMessageProperties { Content = Content, AllowedMentions = Mentions.UsersOnly() })
            {
                AppliedTags = Tags is { Count: > 0 } ? Tags : null,
                AutoArchiveDuration = Archive,
                Slowmode = Slowmode,
            },
            ToolArguments.Reason(reason),
            cancellationToken);
    }
}
