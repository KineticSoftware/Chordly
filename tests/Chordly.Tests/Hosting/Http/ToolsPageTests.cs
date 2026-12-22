using Chordly.Configuration;
using Chordly.Hosting.Http;
using Chordly.Hosting.Settings;
using Chordly.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Chordly.Tests.Hosting.Http;

public class ToolsPageTests
{
    private static async Task<(string Html, List<McpServerTool> Tools)> RenderAsync(Action<ChordlyOptions>? configure = null)
    {
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), configure: configure);
        var tools = server.Services.GetServices<McpServerTool>().ToList();
        return (ToolsPage.Render(tools, server.Services.GetRequiredService<ToolFilter>()), tools);
    }

    [Fact]
    public async Task Every_registered_tool_is_listed_with_a_count_in_the_heading()
    {
        var (html, tools) = await RenderAsync();

        Assert.Equal(ExpectedTools.Count, tools.Count);
        Assert.All(tools, t => Assert.Contains($"<code>{t.ProtocolTool.Name}</code>", html, StringComparison.Ordinal));
        Assert.Contains($"{ExpectedTools.Count} tools in ", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_heading_shows_the_version_in_a_chip_with_the_commit_as_its_tooltip()
    {
        var (html, _) = await RenderAsync();

        Assert.Contains(
            $"<h1>Discord MCP tools <span class=\"chip\" title=\"commit {Chordly.Hosting.BuildInfo.Commit}\">v{Chordly.Hosting.BuildInfo.Version}</span></h1>",
            html,
            StringComparison.Ordinal);
    }

    /// <summary>The part of the page for one area: from its heading to the next area's.</summary>
    private static string Area(string html, string area)
    {
        var start = html.IndexOf($"<h2 id=\"a-{area}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no {area} area");
        var end = html.IndexOf("<h2 ", start + 1, StringComparison.Ordinal);
        return end < 0 ? html[start..] : html[start..end];
    }

    /// <summary>The part of an area for one class (read, write, destructive), or an empty string when it has none.</summary>
    private static string Class(string html, string area, string kind)
    {
        var text = Area(html, area);
        var start = text.IndexOf($"<h3 id=\"a-{area}-{kind}\"", StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        var end = text.IndexOf("<h3 ", start + 1, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }

    [Fact]
    public async Task The_page_is_grouped_by_area_first_and_then_by_read_write_destructive()
    {
        var (html, _) = await RenderAsync();

        Assert.Contains("href=\"#a-Emojis\">Emojis (", html, StringComparison.Ordinal);
        Assert.Contains("href=\"#a-Identity\">Identity (", html, StringComparison.Ordinal);
        var members = Area(html, "Members");
        var read = members.IndexOf("<h3 id=\"a-Members-read\"", StringComparison.Ordinal);
        var write = members.IndexOf("<h3 id=\"a-Members-write\"", StringComparison.Ordinal);
        var destructive = members.IndexOf("<h3 id=\"a-Members-destructive\"", StringComparison.Ordinal);
        Assert.True(read >= 0 && read < write && write < destructive);
    }

    [Fact]
    public async Task An_area_without_a_class_does_not_show_an_empty_heading()
    {
        var (html, _) = await RenderAsync();

        Assert.DoesNotContain("(0)", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("get_server", "Server", "read")]
    [InlineData("read_messages", "Messages", "read")]
    [InlineData("send_message", "Messages", "write")]
    [InlineData("save_role", "Roles", "write")]
    [InlineData("ban_member", "Members", "destructive")]
    [InlineData("delete_channel", "Channels", "destructive")]
    public async Task Each_tool_is_listed_in_its_own_area_and_class_and_nowhere_else(string tool, string area, string kind)
    {
        var (html, _) = await RenderAsync();

        Assert.Contains($"<code>{tool}</code>", Class(html, area, kind), StringComparison.Ordinal);
        foreach (var other in new[] { "read", "write", "destructive" }.Where(k => k != kind))
        {
            Assert.DoesNotContain($"<code>{tool}</code>", Class(html, area, other), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Tools_show_the_discord_permissions_they_need()
    {
        var (html, _) = await RenderAsync();

        var ban = html[html.IndexOf("<code>ban_member</code>", StringComparison.Ordinal)..];
        ban = ban[..ban.IndexOf("</section>", StringComparison.Ordinal)];
        Assert.Contains("Ban Members", ban, StringComparison.Ordinal);
        Assert.Contains("<th>Parameter</th>", ban, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_tool_appears_exactly_once()
    {
        var (html, tools) = await RenderAsync();

        Assert.Equal(tools.Count, html.Split("<section class=\"tool\"").Length - 1);
        Assert.All(tools, t => Assert.Equal(1, html.Split($"<code>{t.ProtocolTool.Name}</code>").Length - 1));
    }

    [Fact]
    public async Task Parameters_show_their_type_and_which_are_required()
    {
        var (html, _) = await RenderAsync();

        Assert.Contains("<code>guildId</code>", html, StringComparison.Ordinal);
        Assert.Contains("class=\"req\">required</span>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tool_filter_hides_tools_and_says_so()
    {
        var (html, tools) = await RenderAsync(o => o.Tools.Groups = "Messages");

        Assert.Contains("<code>read_messages</code>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<code>ban_member</code>", html, StringComparison.Ordinal);
        Assert.Contains($"of {tools.Count} tools are offered", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_from_a_tool_is_escaped_and_the_page_has_no_scripts()
    {
        var evil = McpServerTool.Create(
            ([System.ComponentModel.Description("<img src=x onerror=alert(2)>")] string value) => value,
            new McpServerToolCreateOptions { Name = "evil_tool", Title = "<script>alert(1)</script>", Description = "<script>alert(1)</script> & more" });

        var html = ToolsPage.Render([evil], new ToolFilter(new ToolFilterOptions()));

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp; more", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;</span>", html, StringComparison.Ordinal); // the title
        Assert.Contains("&lt;img src=x onerror=alert(2)&gt;", html, StringComparison.Ordinal); // a parameter description
        Assert.Contains("default-src 'none'", ToolsPage.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("script-src", ToolsPage.ContentSecurityPolicy, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tool_with_no_parameters_says_so_on_the_tools_page()
    {
        var tool = McpServerTool.Create(() => "pong", new McpServerToolCreateOptions { Name = "ping", ReadOnly = true });

        var html = ToolsPage.Render([tool], new ToolFilter(new ToolFilterOptions()));

        Assert.Contains("No parameters.", html, StringComparison.Ordinal);
    }
}
