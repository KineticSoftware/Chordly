using System.Text;
using Chordly.Common;
using Chordly.Messages;

namespace Chordly.Tests.Messages;

public class SearchPageTests
{
    private static async Task<PooledJson> AnswerAsync(string json)
        => (await PooledJson.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)), TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task Hits_of_several_answers_are_kept_in_order_up_to_the_number_wanted()
    {
        using var page = new SearchPage(3);

        Assert.Equal(2, page.Add(await AnswerAsync("""{"total_results":9,"messages":[[{"id":"1"}],[{"id":"2"}]]}""")));
        Assert.Equal(2, page.Add(await AnswerAsync("""{"total_results":8,"messages":[[{"id":"3"}],[{"id":"4"}]]}""")));

        Assert.Equal(["1", "2", "3"], page.Messages.Select(m => m.GetProperty("id").GetString()!));
        Assert.Equal(9, page.Total);
        Assert.False(page.Indexing);
    }

    [Fact]
    public async Task Null_groups_and_messages_are_passed_over_but_groups_count_for_the_offset()
    {
        using var page = new SearchPage(25);

        Assert.Equal(3, page.Add(await AnswerAsync("""{"total_results":null,"messages":[null,[null,{"id":"1"}],[]]}""")));

        Assert.Single(page.Messages);
        Assert.Null(page.Total);
    }

    [Fact]
    public async Task A_message_of_an_earlier_answer_is_passed_over_but_counts_for_the_offset()
    {
        using var page = new SearchPage(25);

        page.Add(await AnswerAsync("""{"messages":[[{"id":"1"}],[{"id":"12"}]]}"""));

        Assert.Equal(3, page.Add(await AnswerAsync("""{"messages":[[{"id":"12"}],[{"id":"2"}],[{"id":"1"}]]}""")));
        Assert.Equal(["1", "12", "2"], page.Messages.Select(m => m.GetProperty("id").GetString()!));
    }

    [Theory]
    [InlineData(60, 45, 60)]
    [InlineData(45, 60, 60)]
    public async Task The_total_is_the_highest_that_discord_gave(int first, int second, int expected)
    {
        using var page = new SearchPage(100);

        page.Add(await AnswerAsync($$"""{"total_results":{{first}},"messages":[[{"id":"1"}]]}"""));
        page.Add(await AnswerAsync($$"""{"total_results":{{second}},"messages":[[{"id":"2"}]]}"""));
        page.Add(await AnswerAsync("""{"messages":[[{"id":"3"}]]}"""));

        Assert.Equal(expected, page.Total);
    }

    [Theory]
    [InlineData("""{"message":"Index not yet available. Try again later","code":110000}""")]
    [InlineData("""{"messages":null}""")]
    [InlineData("null")]
    public async Task An_answer_without_messages_means_there_is_no_index_yet(string json)
    {
        using var page = new SearchPage(25);

        Assert.Equal(0, page.Add(await AnswerAsync(json)));
        Assert.True(page.Indexing);
    }

    [Fact]
    public async Task No_body_means_there_is_no_index_yet_unless_there_were_hits()
    {
        using var none = new SearchPage(25);
        using var some = new SearchPage(25);
        some.Add(await AnswerAsync("""{"total_results":9,"messages":[[{"id":"1"}]]}"""));

        Assert.Equal(0, none.Add(null));
        Assert.Equal(0, some.Add(null));

        Assert.True(none.Indexing);
        Assert.False(some.Indexing);
        Assert.Equal(9, some.Total);
    }

    [Fact]
    public async Task An_empty_page_ends_the_search_and_is_not_an_index_being_built()
    {
        using var page = new SearchPage(25);

        Assert.Equal(0, page.Add(await AnswerAsync("""{"total_results":0,"messages":[]}""")));
        Assert.False(page.Indexing);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task Disposing_gives_back_the_memory_of_every_answer()
    {
        var page = new SearchPage(25);
        page.Add(await AnswerAsync("""{"messages":[[{"id":"1"}]]}"""));
        page.Add(await AnswerAsync("""{"messages":[[{"id":"2"}]]}"""));

        page.Dispose();

        Assert.All(page.Messages, m => Assert.Throws<ObjectDisposedException>(() => m.GetProperty("id")));
    }
}
