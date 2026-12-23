using System.Text.Json.Nodes;
using System.Text;
using Chordly.Common;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>
/// The filters of Discord's server-wide message search and the request that carries them. NetCord's search method lacks three of
/// Discord's filters (mentioned role, replied-to user, replied-to message), so the whole search is a raw request: one place builds
/// the query for every filter, and the answers are read as JSON.
/// </summary>
internal sealed record MessageSearch
{
    /// <summary>Discord returns at most this many hits per request.</summary>
    internal const int PageSize = 25;

    private const int MaxContentLength = 1024;

    private static readonly string[] s_authorTypes = ["user", "bot", "webhook"];
    private static readonly string[] s_has = ["link", "embed", "file", "image", "video", "sound", "sticker", "poll", "snapshot"];
    private static readonly string[] s_embedTypes = ["image", "video", "gif", "sound", "article"];

    public string? Content { get; init; }

    public int? Slop { get; init; }

    public ulong[] AuthorIds { get; init; } = [];

    public string[] AuthorTypes { get; init; } = [];

    public ulong[] Mentions { get; init; } = [];

    public ulong[] MentionsRoleIds { get; init; } = [];

    public ulong[] RepliedToUserIds { get; init; } = [];

    public ulong[] RepliedToMessageIds { get; init; } = [];

    public bool? MentionEveryone { get; init; }

    public ulong? MinId { get; init; }

    public ulong? MaxId { get; init; }

    public string[] Has { get; init; } = [];

    public string[] LinkHostnames { get; init; } = [];

    public string[] EmbedProviders { get; init; } = [];

    public string[] EmbedTypes { get; init; } = [];

    public string[] AttachmentExtensions { get; init; } = [];

    public string[] AttachmentFilenames { get; init; } = [];

    public bool? Pinned { get; init; }

    public bool? IncludeNsfw { get; init; }

    public string? SortBy { get; init; }

    public string? SortOrder { get; init; }

    public int Offset { get; init; }

    /// <summary>Whether anything narrows the search besides the text, the author and the paging.</summary>
    public bool HasOtherFilters
        => Slop is not null || AuthorTypes.Length > 0 || Mentions.Length > 0 || MentionsRoleIds.Length > 0 || RepliedToUserIds.Length > 0
           || RepliedToMessageIds.Length > 0 || MentionEveryone is not null || MinId is not null || MaxId is not null || Has.Length > 0
           || LinkHostnames.Length > 0 || EmbedProviders.Length > 0 || EmbedTypes.Length > 0 || AttachmentExtensions.Length > 0
           || AttachmentFilenames.Length > 0 || Pinned is not null || IncludeNsfw is not null || SortBy is not null || SortOrder is not null || Offset != 0;

    /// <summary>Whether the search has anything to look for.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Content) && AuthorIds.Length == 0 && !HasOtherFilters;

    /// <summary>Refuses a channel scan with no text, or with a filter only the server-wide search has.</summary>
    /// <param name="searchText">The text to scan for.</param>
    /// <returns>The text.</returns>
    public string RequireScannable(string? searchText)
    {
        var text = ToolArguments.RequireText(searchText, nameof(searchText));
        return HasOtherFilters
            ? throw new McpException("The filters (sortBy, slop, authorType, mentions, has, minId and the others) only work in the server-wide search; leave channelId out to use them.")
            : text;
    }

    /// <summary>Refuses a server-wide search with nothing to look for, or with more text than Discord takes.</summary>
    public void RequireSearchable()
    {
        if (IsEmpty)
        {
            throw new McpException("Give searchText or at least one filter (authorId, authorType, mentions, has, minId and so on).");
        }

        if (Content is { Length: > MaxContentLength })
        {
            throw new McpException($"searchText is too long for the server-wide search; Discord allows at most {MaxContentLength} characters.");
        }
    }

    /// <summary>Reads comma-separated words of a fixed set, where a word may be turned around with <c>not_</c> or a leading <c>-</c>.</summary>
    /// <param name="csv">The comma-separated words, or null.</param>
    /// <param name="name">The tool parameter name for error messages.</param>
    /// <param name="allowed">The words Discord knows.</param>
    /// <param name="negatable">Whether <c>not_word</c> and <c>-word</c> are accepted.</param>
    /// <returns>The words in Discord's spelling (<c>-word</c> for a negated one), without repeats.</returns>
    internal static string[] Terms(string? csv, string name, string[] allowed, bool negatable)
    {
        List<string> found = [];
        foreach (var raw in ToolArguments.Words(csv))
        {
            var word = raw.ToLowerInvariant().Replace(' ', '_');
            var negative = false;
            if (negatable && (word.StartsWith('-') || word.StartsWith("not_", StringComparison.Ordinal)))
            {
                negative = true;
                word = word.StartsWith('-') ? word[1..] : word[4..];
            }

            if (word == "gifv")
            {
                word = "gif";
            }

            if (!allowed.Contains(word, StringComparer.Ordinal))
            {
                throw new McpException($"{name} must be a comma-separated list of: {string.Join(", ", allowed)}{(negatable ? " (put not_ in front of one to exclude it)" : string.Empty)}. Got '{raw}'.");
            }

            var term = negative ? "-" + word : word;
            if (!found.Contains(term))
            {
                found.Add(term);
            }
        }

        return [.. found];
    }

    /// <summary>Reads the tool's text arguments into a search.</summary>
    /// <param name="args">The raw argument texts.</param>
    /// <returns>The search.</returns>
    internal static MessageSearch Parse(MessageSearchArguments args) => new()
    {
        Content = string.IsNullOrWhiteSpace(args.SearchText) ? null : args.SearchText,
        Slop = ToolArguments.OptionalRange(args.Slop, 0, 100, "slop"),
        AuthorIds = ToolArguments.Ids(args.AuthorId, "authorId"),
        AuthorTypes = Terms(args.AuthorType, "authorType", s_authorTypes, negatable: true),
        Mentions = ToolArguments.Ids(args.Mentions, "mentions"),
        MentionsRoleIds = ToolArguments.Ids(args.MentionsRoleId, "mentionsRoleId"),
        RepliedToUserIds = ToolArguments.Ids(args.RepliedToUserId, "repliedToUserId"),
        RepliedToMessageIds = ToolArguments.Ids(args.RepliedToMessageId, "repliedToMessageId"),
        MentionEveryone = args.MentionEveryone,
        MinId = SnowflakeParser.Optional(args.MinId, "minId"),
        MaxId = SnowflakeParser.Optional(args.MaxId, "maxId"),
        Has = Terms(args.Has, "has", s_has, negatable: true),
        LinkHostnames = Strings(args.LinkHostname),
        EmbedProviders = Strings(args.EmbedProvider),
        EmbedTypes = Terms(args.EmbedType, "embedType", s_embedTypes, negatable: false),
        AttachmentExtensions = Strings(args.AttachmentExtension),
        AttachmentFilenames = Strings(args.AttachmentFilename),
        Pinned = args.Pinned,
        IncludeNsfw = args.IncludeNsfw,
        SortBy = args.SortBy is null ? null : ToolArguments.Choice(args.SortBy, "sortBy", ("relevance", "relevance"), ("timestamp", "timestamp"), ("time", "timestamp")),
        SortOrder = args.SortOrder is null
            ? null
            : ToolArguments.Choice(args.SortOrder, "sortOrder", ("asc", "asc"), ("ascending", "asc"), ("oldest", "asc"), ("desc", "desc"), ("descending", "desc"), ("newest", "desc")),
        Offset = ToolArguments.OptionalRange(args.Offset, 0, 9975, "offset") ?? 0,
    };

    /// <summary>The query string for one page of hits.</summary>
    /// <param name="limit">How many hits to ask for (up to 25).</param>
    /// <param name="offset">How many hits to skip.</param>
    /// <returns>The query string, with its leading <c>?</c>, already escaped.</returns>
    internal string Query(int limit, int offset)
    {
        StringBuilder q = new("?");
        Add(q, "sort_by", SortBy);
        Add(q, "sort_order", SortOrder);
        Add(q, "content", Content);
        Add(q, "slop", Slop?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AddAll(q, "author_id", AuthorIds);
        AddAll(q, "author_type", AuthorTypes);
        AddAll(q, "mentions", Mentions);
        AddAll(q, "mentions_role_id", MentionsRoleIds);
        AddAll(q, "replied_to_user_id", RepliedToUserIds);
        AddAll(q, "replied_to_message_id", RepliedToMessageIds);
        Add(q, "mention_everyone", MentionEveryone is { } everyone ? (everyone ? "true" : "false") : null);
        Add(q, "min_id", MinId?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add(q, "max_id", MaxId?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        AddAll(q, "has", Has);
        AddAll(q, "link_hostname", LinkHostnames);
        AddAll(q, "embed_provider", EmbedProviders);
        AddAll(q, "embed_type", EmbedTypes);
        AddAll(q, "attachment_extension", AttachmentExtensions);
        AddAll(q, "attachment_filename", AttachmentFilenames);
        Add(q, "pinned", Pinned is { } pinned ? (pinned ? "true" : "false") : null);
        Add(q, "include_nsfw", IncludeNsfw is { } nsfw ? (nsfw ? "true" : "false") : null);
        Add(q, "limit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add(q, "offset", offset.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return q.ToString();
    }

    /// <summary>Runs the search, page by page, until enough hits are collected or Discord has no more.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="wanted">How many hits to return at most.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The hits, how many Discord says match in all, and whether Discord is still building its index.</returns>
    internal async Task<SearchPage> RunAsync(RestClient rest, ulong guild, int wanted, CancellationToken cancellationToken)
    {
        List<JsonNode> hits = [];
        int? total = null;
        var offset = Offset;
        while (hits.Count < wanted)
        {
            var answer = await RawRest.GetAsync(rest, $"/guilds/{guild}/messages/search", cancellationToken, Query(Math.Min(PageSize, wanted - hits.Count), offset));
            if (answer?["messages"] is not JsonArray groups)
            {
                // Discord answers "index not yet available" (code 110000) while it builds the search index for a server.
                return new SearchPage(hits, total, hits.Count == 0);
            }

            total = answer["total_results"]?.GetValue<int>() ?? total;
            if (groups.Count == 0)
            {
                break;
            }

            foreach (var group in groups)
            {
                foreach (var message in group?.AsArray() ?? [])
                {
                    if (message is not null && hits.Count < wanted)
                    {
                        hits.Add(message);
                    }
                }
            }

            offset += groups.Count;
        }

        return new SearchPage(hits, total, Indexing: false);
    }

    /// <summary>Reads comma-separated free text, dropping repeats.</summary>
    /// <param name="csv">The comma-separated values, or null.</param>
    /// <returns>The distinct values in order.</returns>
    private static string[] Strings(string? csv)
    {
        var words = ToolArguments.Words(csv);
        var count = 0;
        foreach (var word in words)
        {
            if (Array.IndexOf(words, word, 0, count) < 0)
            {
                words[count++] = word;
            }
        }

        return count == words.Length ? words : words[..count];
    }

    /// <summary>Adds <c>key=value</c> to the query when there is a value.</summary>
    /// <param name="q">The query being built.</param>
    /// <param name="key">The query parameter name.</param>
    /// <param name="value">The value, unescaped, or null to add nothing.</param>
    private static void Add(StringBuilder q, string key, string? value)
    {
        if (value is null)
        {
            return;
        }

        q.Append(q.Length > 1 ? "&" : string.Empty).Append(key).Append('=').Append(Uri.EscapeDataString(value));
    }

    /// <summary>Adds the key once for each value, the way Discord takes a list.</summary>
    /// <param name="q">The query being built.</param>
    /// <param name="key">The query parameter name.</param>
    /// <param name="values">The values, unescaped.</param>
    private static void AddAll(StringBuilder q, string key, IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            Add(q, key, value);
        }
    }

    /// <summary>Adds the key once for each ID, the way Discord takes a list; the digits are written straight into the query.</summary>
    /// <param name="q">The query being built.</param>
    /// <param name="key">The query parameter name.</param>
    /// <param name="values">The IDs.</param>
    private static void AddAll(StringBuilder q, string key, ulong[] values)
    {
        foreach (var value in values)
        {
            q.Append(q.Length > 1 ? "&" : string.Empty).Append(key).Append('=').Append(System.Globalization.CultureInfo.InvariantCulture, $"{value}");
        }
    }
}

/// <summary>The hits of one search.</summary>
/// <param name="Messages">The messages, as Discord sent them.</param>
/// <param name="Total">How many messages match in all, when Discord said.</param>
/// <param name="Indexing">True when Discord has no index for the server yet.</param>
internal sealed record SearchPage(List<JsonNode> Messages, int? Total, bool Indexing);

/// <summary>The text arguments of <c>search_messages</c>' server-wide search.</summary>
internal sealed record MessageSearchArguments
{
    public string? SearchText { get; init; }

    public string? AuthorId { get; init; }

    public int? Slop { get; init; }

    public string? AuthorType { get; init; }

    public string? Mentions { get; init; }

    public string? MentionsRoleId { get; init; }

    public string? RepliedToUserId { get; init; }

    public string? RepliedToMessageId { get; init; }

    public bool? MentionEveryone { get; init; }

    public string? MinId { get; init; }

    public string? MaxId { get; init; }

    public string? Has { get; init; }

    public string? LinkHostname { get; init; }

    public string? EmbedProvider { get; init; }

    public string? EmbedType { get; init; }

    public string? AttachmentExtension { get; init; }

    public string? AttachmentFilename { get; init; }

    public bool? Pinned { get; init; }

    public bool? IncludeNsfw { get; init; }

    public string? SortBy { get; init; }

    public string? SortOrder { get; init; }

    public int? Offset { get; init; }
}
