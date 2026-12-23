using Chordly.Messages;
using ModelContextProtocol;

namespace Chordly.Tests.Messages;

/// <summary>The filters of the server-wide message search and the query they become.</summary>
public class MessageSearchTests
{
    private static MessageSearch Parse(MessageSearchArguments args) => MessageSearch.Parse(args);

    [Fact]
    public void Every_filter_becomes_its_own_query_parameter()
    {
        var search = Parse(new MessageSearchArguments
        {
            SearchText = "release notes",
            AuthorId = "11,12",
            Slop = 3,
            AuthorType = "user, not_bot",
            Mentions = "21",
            MentionsRoleId = "31,32",
            RepliedToUserId = "41",
            RepliedToMessageId = "51",
            MentionEveryone = true,
            MinId = "61",
            MaxId = "62",
            Has = "link,not_poll",
            LinkHostname = "github.com,example.org",
            EmbedProvider = "YouTube",
            EmbedType = "gifv,video",
            AttachmentExtension = "png,pdf",
            AttachmentFilename = "notes",
            Pinned = false,
            IncludeNsfw = true,
            SortBy = "time",
            SortOrder = "Oldest",
            Offset = 50,
        });

        var query = search.Query(25, 50);

        Assert.StartsWith("?", query, StringComparison.Ordinal);
        foreach (var expected in new[]
        {
            "sort_by=timestamp", "sort_order=asc", "content=release%20notes", "slop=3", "author_id=11", "author_id=12", "author_type=user", "author_type=-bot",
            "mentions=21", "mentions_role_id=31", "mentions_role_id=32", "replied_to_user_id=41", "replied_to_message_id=51", "mention_everyone=true",
            "min_id=61", "max_id=62", "has=link", "has=-poll", "link_hostname=github.com", "link_hostname=example.org", "embed_provider=YouTube",
            "embed_type=gif", "embed_type=video", "attachment_extension=png", "attachment_extension=pdf", "attachment_filename=notes", "pinned=false",
            "include_nsfw=true", "limit=25", "offset=50",
        })
        {
            Assert.Contains(expected, query.Split('&', '?'));
        }
    }

    [Fact]
    public void Nothing_is_sent_for_a_filter_that_was_not_given()
    {
        var query = Parse(new MessageSearchArguments { SearchText = "hi" }).Query(10, 0);

        Assert.Equal("?content=hi&limit=10&offset=0", query);
    }

    [Theory]
    [InlineData("user,bot,webhook", new[] { "user", "bot", "webhook" })]
    [InlineData("NOT_BOT, -webhook, not bot", new[] { "-bot", "-webhook" })]
    [InlineData(null, new string[0])]
    [InlineData("user,user", new[] { "user" })]
    public void Author_types_are_read_with_their_negations(string? text, string[] expected)
        => Assert.Equal(expected, MessageSearch.Terms(text, "authorType", ["user", "bot", "webhook"], negatable: true));

    [Fact]
    public void An_unknown_word_lists_the_ones_Discord_knows()
    {
        var ex = Assert.Throws<McpException>(() => MessageSearch.Terms("video,sparkle", "has", ["link", "video"], negatable: true));

        Assert.Contains("has must be a comma-separated list of: link, video", ex.Message, StringComparison.Ordinal);
        Assert.Contains("put not_ in front", ex.Message, StringComparison.Ordinal);
        Assert.Contains("'sparkle'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_embed_type_cannot_be_negated()
        => Assert.Throws<McpException>(() => Parse(new MessageSearchArguments { EmbedType = "not_image" }));

    [Theory]
    [InlineData("slop", 101)]
    [InlineData("offset", 9976)]
    [InlineData("offset", -1)]
    public void Numbers_outside_what_Discord_takes_are_refused(string field, int value)
    {
        var args = field == "slop" ? new MessageSearchArguments { Slop = value } : new MessageSearchArguments { Offset = value };

        var ex = Assert.Throws<McpException>(() => Parse(args));

        Assert.Contains(field, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sortBy", "loudest")]
    [InlineData("sortOrder", "sideways")]
    public void Sorting_words_that_do_not_exist_are_refused(string field, string value)
    {
        var args = field == "sortBy" ? new MessageSearchArguments { SortBy = value } : new MessageSearchArguments { SortOrder = value };

        var ex = Assert.Throws<McpException>(() => Parse(args));

        Assert.Contains(field, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_search_with_no_text_filter_or_author_is_empty_and_one_with_only_a_filter_is_not()
    {
        Assert.True(Parse(new MessageSearchArguments { SearchText = "  " }).IsEmpty);
        Assert.False(Parse(new MessageSearchArguments { Pinned = true }).IsEmpty);
        Assert.False(Parse(new MessageSearchArguments { AuthorId = "11" }).IsEmpty);
        Assert.False(Parse(new MessageSearchArguments { AuthorId = "11" }).HasOtherFilters);
        Assert.True(Parse(new MessageSearchArguments { Offset = 25 }).HasOtherFilters);
    }

    [Fact]
    public void A_channel_scan_takes_text_and_no_filters()
    {
        var plain = MessageSearch.Parse(new MessageSearchArguments { SearchText = "a" });
        var filtered = MessageSearch.Parse(new MessageSearchArguments { SearchText = "a", Offset = 1 });

        Assert.Equal("a", plain.RequireScannable("a"));
        Assert.Contains("server-wide search", Assert.Throws<McpException>(() => filtered.RequireScannable("a")).Message, StringComparison.Ordinal);
        Assert.StartsWith("searchText", Assert.Throws<McpException>(() => filtered.RequireScannable(" ")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_server_wide_search_needs_something_to_look_for_within_discords_limit()
    {
        static MessageSearch Search(string? text) => MessageSearch.Parse(new MessageSearchArguments { SearchText = text });

        Assert.Null(Record.Exception(() => Search(new string('a', 1024)).RequireSearchable()));
        Assert.StartsWith("Give searchText", Assert.Throws<McpException>(() => Search(null).RequireSearchable()).Message, StringComparison.Ordinal);
        Assert.Contains("at most 1024", Assert.Throws<McpException>(() => Search(new string('a', 1025)).RequireSearchable()).Message, StringComparison.Ordinal);
    }
}
