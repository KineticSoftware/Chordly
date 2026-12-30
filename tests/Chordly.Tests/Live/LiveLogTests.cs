namespace Chordly.Tests.Live;

/// <summary>Finding a line in what a server process wrote.</summary>
public class LiveLogTests
{
    [Fact]
    public async Task A_line_that_comes_later_is_waited_for()
    {
        var log = new LiveLog();
        log.Add("the first line");

        var waiting = log.WaitAsync("second", TimeSpan.FromSeconds(30));
        log.Add("the second line");

        Assert.Equal("the second line", await waiting);
        Assert.Equal("the first line", log.Find("first"));
    }

    [Fact]
    public async Task A_line_that_never_comes_is_not_waited_for_without_end()
        => Assert.Null(await new LiveLog().WaitAsync("nothing", TimeSpan.FromMilliseconds(1)));
}
