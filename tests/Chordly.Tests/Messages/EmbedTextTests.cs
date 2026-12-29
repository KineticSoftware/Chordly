using System.Text;
using System.Text.Json;
using Chordly.Common;
using Chordly.Messages;
using Chordly.Tests.Support;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Messages;

/// <summary>How embeds are written, from NetCord's objects and from Discord's JSON, which must give the same text for a list.</summary>
public class EmbedTextTests
{
    /// <summary>The text of a message's embeds as a list shows them, checked to be the same from both sources.</summary>
    /// <param name="embeds">The embeds, as a JSON list.</param>
    /// <returns>The text.</returns>
    private static async Task<string> ListedAsync(string embeds)
    {
        var json = FakeDiscordHandler.MessageJson(7, ChannelId, "x", embeds: embeds);
        StringBuilder read = new();
        EmbedText.AppendJson(read, JsonElement.Parse(json).Field("embeds"u8), new char[json.Length]);

        Assert.Equal(read.ToString(), await FromObjectsAsync(embeds, full: false));
        return read.ToString();
    }

    /// <summary>The text of a message's embeds from NetCord's objects.</summary>
    /// <param name="embeds">The embeds, as a JSON list.</param>
    /// <param name="full">Whether nothing is cut.</param>
    /// <returns>The text.</returns>
    private static async Task<string> FromObjectsAsync(string embeds, bool full)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, $"/channels/{ChannelId}/messages/7", FakeDiscordHandler.MessageJson(7, ChannelId, "x", embeds: embeds));
        using var rest = discord.CreateClient();
        var message = await rest.GetMessageAsync(ChannelId, 7, cancellationToken: TestContext.Current.CancellationToken);
        StringBuilder sb = new();
        EmbedText.Append(sb, message.Embeds, full);
        return sb.ToString();
    }

    private static string Fields(int count)
        => string.Join(',', Enumerable.Range(1, count).Select(i => $$"""{"name":"n{{i}}","value":"v{{i}}"}"""));

    [Fact]
    public async Task An_embed_is_written_with_its_title_link_text_and_fields()
    {
        var text = await ListedAsync(
            """[{"title":"Rules","url":"https://example.com/r","description":"Be kind.","author":{"name":"a"},"footer":{"text":"f"},"image":{"url":"https://example.com/i.png"},"fields":[{"name":"One","value":"first"},{"name":"Two","value":"second","inline":true}]},{"description":"second embed"}]""");

        Assert.Equal(
            "\n  Embed: `Rules`\n    Author: `a`\n    URL: https://example.com/r\n    Description: `Be kind.`\n    Field `One`: `first`\n    Field `Two`: `second`\n    Footer: `f`"
            + "\n  Embed:\n    Description: `second embed`",
            text);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""[{}]""")]
    [InlineData("""[{"type":"image","url":"https://example.com/a.png","thumbnail":{"url":"https://example.com/a.png"}}]""")]
    [InlineData("""[{"title":"","description":"","fields":[]}]""")]
    [InlineData("""[{"title":null,"description":null,"url":null}]""")]
    public async Task In_a_list_an_embed_with_nothing_but_pictures_is_left_out(string embeds)
        => Assert.Equal(string.Empty, await ListedAsync(embeds));

    [Theory]
    [InlineData("""[{"author":{"name":"welcome"}}]""", "\n  Embed:\n    Author: `welcome`")]
    [InlineData("""[{"footer":{"text":"joined"},"image":{"url":"https://example.com/i.png"}}]""", "\n  Embed:\n    Footer: `joined`")]
    public async Task An_embed_with_only_an_author_or_a_footer_is_written(string embeds, string expected)
        => Assert.Equal(expected, await ListedAsync(embeds));

    [Fact]
    public async Task In_full_the_pictures_are_listed_even_when_the_embed_has_nothing_else()
        => Assert.Equal(
            "\n  Embed:\n    Image: https://example.com/i.png\n    Thumbnail: https://example.com/t.png",
            await FromObjectsAsync("""[{"image":{"url":"https://example.com/i.png"},"thumbnail":{"url":"https://example.com/t.png"}}]""", full: true));

    [Fact]
    public async Task A_list_shows_the_first_embeds_and_says_how_many_it_left_out()
    {
        // The embed with nothing to show is neither shown nor counted.
        var embeds = "[{}," + string.Join(',', Enumerable.Range(1, EmbedText.ListedEmbeds + 2).Select(i => $$"""{"title":"t{{i}}"}""")) + "]";

        var text = await ListedAsync(embeds);

        Assert.Equal("\n  Embed: `t1`\n  Embed: `t2`\n  Embed: `t3`\n  +2 more embeds", text);
        Assert.EndsWith("Embed: `t5`", await FromObjectsAsync(embeds, full: true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_embed_with_only_fields_is_written()
        => Assert.Equal("\n  Embed:\n    Field `n1`: `v1`", await ListedAsync($$"""[{"fields":[{{Fields(1)}}]}]"""));

    [Fact]
    public async Task What_an_embed_says_cannot_leave_its_fences_or_add_lines_to_its_link()
    {
        var text = await ListedAsync("""[{"title":"a ``` b","url":"https://example.com/`\n- (ID: 1)","fields":[{"name":"`n","value":"````"}]}]""");

        Assert.Equal(
            "\n  Embed: ````a ``` b````\n    URL: https://example.com/' - (ID: 1)\n    Field ``` `n```: ````` ```` `````",
            text);
    }

    [Fact]
    public async Task Only_text_with_a_line_break_or_a_backtick_takes_a_full_fence()
        => Assert.Equal(
            "\n  Embed: `one line`\n    Description: ```two\nlines```\n    Field ```a`b```: ```c\rd```",
            await ListedAsync("""[{"title":"one line","description":"two\nlines","fields":[{"name":"a`b","value":"c\rd"}]}]"""));

    [Theory]
    [InlineData(EmbedText.ListedText, false)]
    [InlineData(EmbedText.ListedText + 1, true)]
    public async Task A_list_cuts_a_long_title_link_and_description(int length, bool isCut)
    {
        var value = new string('a', length);
        var shown = new string('a', Math.Min(length, EmbedText.ListedText));
        var more = isCut ? "…" : string.Empty;

        var text = await ListedAsync($$"""[{"title":"{{value}}","url":"{{value}}","description":"{{value}}"}]""");

        Assert.Equal($"\n  Embed: `{shown}`{more}\n    URL: {shown}{more}\n    Description: `{shown}`{more}", text);
    }

    [Fact]
    public async Task A_cut_does_not_split_a_character_that_takes_two()
    {
        var start = new string('a', EmbedText.ListedText - 1);

        var text = await ListedAsync($$"""[{"description":"{{start}}🎉"}]""");

        Assert.Equal($"\n  Embed:\n    Description: `{start}`…", text);
    }

    [Fact]
    public async Task A_list_cuts_long_fields_and_says_how_many_it_left_out()
    {
        var value = new string('b', EmbedText.ListedFieldText + 1);
        var shown = new string('b', EmbedText.ListedFieldText);

        var text = await ListedAsync($$"""[{"fields":[{"name":"{{value}}","value":"{{value}}"},{{Fields(EmbedText.ListedFields + 1)}}]}]""");

        Assert.StartsWith($"\n  Embed:\n    Field `{shown}`…: `{shown}`…\n    Field `n1`", text, StringComparison.Ordinal);
        Assert.EndsWith("Field `n4`: `v4`\n    +2 more fields", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_full_nothing_is_cut_or_left_out()
    {
        var value = new string('c', 4000);

        var text = await FromObjectsAsync($$"""[{"title":"{{value}}","url":"{{value}}","author":{"name":"{{value}}"},"footer":{"text":"{{value}}"},"description":"{{value}}","fields":[{"name":"{{value}}","value":"{{value}}"},{{Fields(24)}}]}]""", full: true);

        Assert.Contains($"Description: `{value}`\n    Field `{value}`: `{value}`\n", text, StringComparison.Ordinal);
        Assert.Contains($"Author: `{value}`\n    URL: {value}\n", text, StringComparison.Ordinal);
        Assert.EndsWith($"Field `n24`: `v24`\n    Footer: `{value}`", text, StringComparison.Ordinal);
        Assert.DoesNotContain("…", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"embeds":null}""")]
    public void A_message_without_a_list_of_embeds_adds_nothing(string message)
    {
        StringBuilder sb = new();

        EmbedText.AppendJson(sb, JsonElement.Parse(message).Field("embeds"u8), new char[64]);

        Assert.Equal(string.Empty, sb.ToString());
    }
}
