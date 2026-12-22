using Chordly.Server;
using ModelContextProtocol;

namespace Chordly.Tests.Server;

/// <summary>Which extra sections were asked for, and how each is titled.</summary>
public class ServerSectionsTests
{
    [Fact]
    public void Names_are_matched_loosely_and_kept_once_in_the_order_given()
        => Assert.Equal(["voice_regions", "widget", "vanity_url"], ServerSections.Parse("Voice-Regions, widget,WIDGET, vanity_url"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public void No_names_means_no_sections(string? include)
        => Assert.Empty(ServerSections.Parse(include));

    [Fact]
    public void An_unknown_name_is_refused_with_the_known_ones()
    {
        var ex = Assert.Throws<McpException>(() => ServerSections.Parse("widget,roles"));

        Assert.Contains("include 'roles' is not known", ex.Message, StringComparison.Ordinal);
        Assert.Contains("prune_estimate", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_section_goes_under_its_title_or_says_why_it_could_not()
    {
        Assert.Equal("Widget:\nbody", await ServerSections.UnderTitleAsync("Widget", () => Task.FromResult("body")));
        Assert.Equal(
            "Widget: not available. No access.",
            await ServerSections.UnderTitleAsync("Widget", () => Task.FromException<string>(new McpException("No access."))));
    }
}
