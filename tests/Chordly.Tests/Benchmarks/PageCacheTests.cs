using Chordly.Benchmarks.Harness;

namespace Chordly.Tests.Benchmarks;

public class PageCacheTests
{
    private readonly List<(int Start, int Count)> _built = [];
    private readonly PageCache _pages;

    public PageCacheTests() => _pages = new PageCache(250, (start, count) =>
    {
        _built.Add((start, count));
        return new byte[count];
    });

    [Fact]
    public void A_page_is_built_once_and_is_the_same_array_from_then_on()
    {
        Assert.Same(_pages.Get(100, 100), _pages.Get(100, 100));
        Assert.Equal([(100, 100)], _built);
    }

    [Theory]
    [InlineData(200, 100, 200, 50)]
    [InlineData(250, 100, 250, 0)]
    [InlineData(900, 100, 250, 0)]
    public void The_end_of_the_list_shortens_a_page(int start, int limit, int builtFrom, int builtCount)
    {
        Assert.Equal(builtCount, _pages.Get(start, limit).Length);
        Assert.Equal([(builtFrom, builtCount)], _built);
    }
}
