using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Chordly.Common;
using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>The options of a forum post search, as <c>list_threads</c> was given them.</summary>
/// <param name="Search">Words in the title, or null.</param>
/// <param name="TagIds">Comma-separated tag IDs, or null.</param>
/// <param name="SortBy">The sort order, or null.</param>
/// <param name="TagSetting">all or any, or null.</param>
/// <param name="SortOrder">asc or desc, or null.</param>
/// <param name="MinId">Only posts after this ID, or null.</param>
/// <param name="MaxId">Only posts before this ID, or null.</param>
/// <param name="Offset">How many posts to skip, or null.</param>
/// <param name="Limit">How many posts to return, 1 to 25.</param>
internal sealed record ThreadSearch(string? Search, string? TagIds, string? SortBy, string? TagSetting, string? SortOrder, string? MinId, string? MaxId, int? Offset, int Limit)
{
    /// <summary>The most posts one search returns.</summary>
    public const int MaxLimit = 25;

    private const int MaxSearchWords = 100;

    /// <summary>Checks the search and builds Discord's query string.</summary>
    /// <param name="channelId">ID of the forum or media channel, or null (which is refused).</param>
    /// <param name="status">The status argument, which does not combine with a search.</param>
    /// <returns>The forum, the tags to check it has, and the query.</returns>
    public (ChannelId ForumId, List<ulong> Tags, string Query) ToQuery(ChannelId? channelId, string? status)
    {
        if (status is not null)
        {
            throw new McpException("status does not combine with the search options (search, tagIds, tagSetting, sortBy, sortOrder, minId, maxId, offset).");
        }

        if (channelId is not { } forumId)
        {
            throw new McpException("channelId (a forum or media channel) is required to search its posts.");
        }

        ToolArguments.Range(Limit, 1, MaxLimit, "limit");
        var tags = TagIds is null ? [] : ForumTagInput.ParseIds(TagIds);
        var sort = SortBy is null
            ? null
            : ToolArguments.Choice(SortBy, "sortBy", ("relevance", "relevance"), ("creation_time", "creation_time"), ("last_message_time", "last_message_time"), ("archive_time", "archive_time"));
        if (Search is { Length: > MaxSearchWords })
        {
            throw new McpException($"search can be at most {MaxSearchWords} characters.");
        }

        var query = StringBuilders.Rent().Append("?limit=").Append(Limit.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(Search))
        {
            query.Append("&name=").Append(Uri.EscapeDataString(Search.Trim()));
        }

        foreach (var tag in tags)
        {
            query.Append(CultureInfo.InvariantCulture, $"&tag={tag}");
        }

        var setting = TagSetting is null
            ? null
            : ToolArguments.Choice(TagSetting, "tagSetting", ("all", "match_all"), ("match_all", "match_all"), ("any", "match_some"), ("some", "match_some"), ("match_some", "match_some"));
        if (setting is not null || tags.Count > 1)
        {
            query.Append("&tag_setting=").Append(setting ?? "match_all");
        }

        if (sort is not null)
        {
            query.Append("&sort_by=").Append(sort);
        }

        if (SortOrder is not null)
        {
            query.Append("&sort_order=").Append(ToolArguments.Choice(SortOrder, "sortOrder", ("asc", "asc"), ("ascending", "asc"), ("oldest", "asc"), ("desc", "desc"), ("descending", "desc"), ("newest", "desc")));
        }

        if (SnowflakeParser.Optional(MinId, "minId") is { } after)
        {
            query.Append(CultureInfo.InvariantCulture, $"&min_id={after}");
        }

        if (SnowflakeParser.Optional(MaxId, "maxId") is { } before)
        {
            query.Append(CultureInfo.InvariantCulture, $"&max_id={before}");
        }

        if (ToolArguments.OptionalRange(Offset, 0, 9975, "offset") is { } skip && skip > 0)
        {
            query.Append(CultureInfo.InvariantCulture, $"&offset={skip}");
        }

        return (forumId, tags, StringBuilders.ToStringAndReturn(query));
    }

    /// <summary>Runs a search after checking the channel is a forum with the tags asked for.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="forumId">ID of the forum or media channel.</param>
    /// <param name="tags">The tag IDs searched for.</param>
    /// <param name="query">The query from <see cref="ToQuery"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    public static async Task<JsonNode?> SendAsync(RestClient rest, GuildId guildId, ChannelId forumId, List<ulong> tags, string query, CancellationToken cancellationToken)
    {
        var parent = await ChannelDescriptions.GetInGuildAsync(rest, guildId, forumId, cancellationToken);
        if (parent is not ForumGuildChannel forum)
        {
            throw new McpException($"Channel {forumId} is not a forum or media channel, so it has no posts to search.");
        }

        ForumTagInput.RequireKnown(forum, tags);
        return await RawRest.GetAsync(rest, $"/channels/{forumId}/threads/search", cancellationToken, query);
    }

    /// <summary>The posts found, or when to try again while Discord builds its index.</summary>
    /// <param name="answer">Discord's answer.</param>
    /// <param name="guildId">ID of the server, for the links.</param>
    /// <returns>The text.</returns>
    public static string Describe(JsonNode? answer, GuildId guildId)
    {
        if (answer?["threads"] is not JsonArray posts)
        {
            // Discord answers 202 while it is still indexing the forum.
            var wait = answer?["retry_after"]?.ToString() ?? "a few";
            return $"Discord is still indexing this forum ({answer?["documents_indexed"] ?? 0} posts so far). Try again in {wait} seconds.";
        }

        if (posts.Count == 0)
        {
            return "No posts matched the search. (Discord adds new posts to its search index after a short delay, so a post made in the last minute may not show yet.)";
        }

        var sb = StringBuilders.Rent();
        sb.Append(CultureInfo.InvariantCulture, $"Found {posts.Count} posts{(answer["has_more"]?.GetValue<bool>() == true ? " (there are more: raise limit or narrow the search)" : string.Empty)}:");
        foreach (var post in posts)
        {
            AppendPost(sb.Append('\n'), post, guildId);
        }

        return StringBuilders.ToStringAndReturn(sb);
    }

    /// <summary>Adds one post found.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="post">The post as Discord sent it.</param>
    /// <param name="guildId">ID of the server, for the link.</param>
    private static void AppendPost(StringBuilder sb, JsonNode? post, GuildId guildId)
    {
        sb.Append($"- **{post?["name"]}** (ID: {post?["id"]})\n  • Messages: {post?["message_count"]}\n  • Archived: {post?["thread_metadata"]?["archived"]}\n  • Created: {post?["thread_metadata"]?["create_timestamp"]}");
        sb.Append("\n  • Tags: ");
        var tags = post?["applied_tags"] as JsonArray;
        for (var i = 0; i < tags?.Count; i++)
        {
            sb.Append(i == 0 ? string.Empty : ", ").Append(tags[i]?.ToString());
        }

        sb.Append(CultureInfo.InvariantCulture, $"\n  • Jump URL: https://discord.com/channels/{guildId}/").Append(post?["id"]?.ToString());
    }
}
