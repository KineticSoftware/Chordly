using System.Text.Json.Nodes;
using Chordly.Channels;
using ModelContextProtocol;

namespace Chordly.Tests.Channels;

/// <summary>The query of a forum search and the text of its answer.</summary>
public class ThreadSearchTests
{
    private static ThreadSearch Search(
        string? search = null, string? tagIds = null, string? sortBy = null, string? tagSetting = null, string? sortOrder = null,
        string? minId = null, string? maxId = null, int? offset = null, int limit = 25)
        => new(search, tagIds, sortBy, tagSetting, sortOrder, minId, maxId, offset, limit);

    [Fact]
    public void Every_option_goes_into_the_query()
    {
        var (forum, tags, query) = Search(" a&b ", "1,2", "Creation_Time", null, "oldest", "3", "4", 5, 6).ToQuery(new(9), null);

        Assert.Equal(9UL, forum.Value);
        Assert.Equal([1UL, 2UL], tags);
        Assert.Equal("?limit=6&name=a%26b&tag=1&tag=2&tag_setting=match_all&sort_by=creation_time&sort_order=asc&min_id=3&max_id=4&offset=5", query);
    }

    [Fact]
    public void One_tag_needs_no_tag_setting_unless_one_is_given()
    {
        Assert.Equal("?limit=25&tag=1", Search(tagIds: "1", offset: 0).ToQuery(new(9), null).Query);
        Assert.Equal("?limit=25&tag=1&tag_setting=match_some", Search(tagIds: "1", tagSetting: "any").ToQuery(new(9), null).Query);
    }

    [Fact]
    public void A_search_needs_a_forum_and_no_status()
    {
        Assert.StartsWith("status does not combine", Assert.Throws<McpException>(() => Search("a").ToQuery(null, "active")).Message, StringComparison.Ordinal);
        Assert.StartsWith("channelId", Assert.Throws<McpException>(() => Search("a", limit: 99).ToQuery(null, null)).Message, StringComparison.Ordinal);
        Assert.StartsWith("limit", Assert.Throws<McpException>(() => Search("a", limit: 99).ToQuery(new(9), null)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_post_is_listed_with_its_tags_and_link()
    {
        var answer = JsonNode.Parse("""{"threads":[{"id":"7","name":"A","message_count":2,"thread_metadata":{"archived":false,"create_timestamp":"c"},"applied_tags":["1","2"]}],"has_more":true}""");

        Assert.Equal(
            "Found 1 posts (there are more: raise limit or narrow the search):\n- **A** (ID: 7)\n  • Messages: 2\n  • Archived: false\n  • Created: c\n  • Tags: 1, 2\n  • Jump URL: https://discord.com/channels/5/7",
            ThreadSearch.Describe(answer, new(5)));
    }

    [Theory]
    [InlineData("""{"documents_indexed":4,"retry_after":2}""", "still indexing this forum (4 posts so far). Try again in 2 seconds.")]
    [InlineData("{}", "still indexing this forum (0 posts so far). Try again in a few seconds.")]
    [InlineData("""{"threads":[]}""", "No posts matched the search.")]
    public void An_answer_without_posts_says_why(string json, string expected)
        => Assert.Contains(expected, ThreadSearch.Describe(JsonNode.Parse(json), new(5)), StringComparison.Ordinal);
}
