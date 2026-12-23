using System.Net;
using Chordly.Configuration;
using Chordly.Hosting;
using Chordly.Tests.Support;
using Microsoft.Extensions.Logging;

namespace Chordly.Tests.Hosting;

public class StartupSummaryTests
{
    private static string? Url(TransportKind transport, string httpUrl, bool toolsPage = true)
        => StartupSummary.ToolsPageUrl(new LaunchOptions(transport, httpUrl), new ChordlyOptions { Http = new HttpAccessOptions { ToolsPage = toolsPage } });

    [Theory]
    [InlineData("http://127.0.0.1:8085", "http://127.0.0.1:8085/tools")]
    [InlineData("http://localhost:9000", "http://localhost:9000/tools")]
    [InlineData("http://0.0.0.0:8085", "http://127.0.0.1:8085/tools")]
    [InlineData("http://*:8085", "http://127.0.0.1:8085/tools")]
    [InlineData("http://127.0.0.1:8086;http://127.0.0.1:8087", "http://127.0.0.1:8086/tools")]
    public void The_start_up_log_gives_an_address_a_browser_can_open_for_the_tools_page(string listen, string expected)
        => Assert.Equal(expected, Url(TransportKind.Http, listen));

    [Fact]
    public void Nothing_is_shown_when_the_page_is_off_or_there_is_no_http_server()
    {
        Assert.Null(Url(TransportKind.Http, "http://127.0.0.1:8085", toolsPage: false));
        Assert.Null(Url(TransportKind.Stdio, "http://127.0.0.1:8085"));
    }

    private static string GuildList(params (ulong Id, string Name)[] guilds)
        => "[" + string.Join(',', guilds.Select(g => $$"""{"id":"{{g.Id}}","name":"{{g.Name}}","icon":null,"owner":false,"permissions":"0","features":[]}""")) + "]";

    private static async Task<IReadOnlyList<(LogLevel Level, string Message)>> SummaryAsync(
        string guildsJson, string? defaultGuild = null, Action<ChordlyOptions>? configure = null, TransportKind transport = TransportKind.Stdio, HttpStatusCode status = HttpStatusCode.OK)
    {
        var discord = new FakeDiscordHandler().On(HttpMethod.Get, "/users/@me/guilds", guildsJson, status);
        CapturedLogs logs = new();
        await using var server = await TestMcpServer.StartAsync(discord, defaultGuild, configure: configure, logs: logs);

        await StartupSummary.LogAsync(server.Services, new LaunchOptions(transport, "http://127.0.0.1:8085"), CancellationToken.None);

        return [.. logs.Lines.Where(l => l.Category == "Chordly.Startup").Select(l => (l.Level, l.Message))];
    }

    [Fact]
    public async Task The_start_up_summary_reports_the_transport_tools_features_servers_and_the_default_server()
    {
        var lines = await SummaryAsync(GuildList((444444444444444444, "Test Server"), (2, "Other")), "444444444444444444", transport: TransportKind.Http, configure: o =>
        {
            o.Http.Token = "secret";
            o.Tools.ReadOnly = true;
            o.Tools.Groups = "messages";
            o.ToolCallTimeoutSeconds = 0;
            o.Presence.Enabled = false;
            o.Commands.Enabled = true;
        });

        var text = string.Join('\n', lines.Select(l => l.Message));
        Assert.Contains("Transport: http http://127.0.0.1:8085/mcp (bearer token required)", text, StringComparison.Ordinal);
        Assert.Contains("Tools page: http://127.0.0.1:8085/tools", text, StringComparison.Ordinal);
        Assert.Contains("(groups messages, read-only); each call is limited to no time", text, StringComparison.Ordinal);
        Assert.Contains("presence off (the bot shows offline), /botname on", text, StringComparison.Ordinal);
        Assert.Contains("The bot is in 2 server(s): Test Server (444444444444444444), Other (2)", text, StringComparison.Ordinal);
        Assert.Contains("Default server: Test Server (444444444444444444)", text, StringComparison.Ordinal);
        Assert.Contains("One line is logged per tool call", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_start_up_summary_describes_a_fixed_status_and_warns_about_a_default_server_the_bot_has_not_joined()
    {
        var lines = await SummaryAsync(GuildList((444444444444444444, "Test Server")), "999999999999999999", configure: o => o.Presence.Activity = "Helping out");

        var text = string.Join('\n', lines.Select(l => l.Message));
        Assert.Contains("Transport: stdio", text, StringComparison.Ordinal);
        Assert.Contains("presence online,", text, StringComparison.Ordinal);
        Assert.DoesNotContain("follows what the bot does", text, StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Level == LogLevel.Warning && l.Message.Contains("999999999999999999", StringComparison.Ordinal) && l.Message.Contains("not one the bot has joined", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2, " (set CHORDLY_DISCORD_GUILD_ID to omit it)")]
    [InlineData(0, "")]
    public async Task The_start_up_summary_says_when_there_is_no_default_server(int count, string hint)
    {
        var guilds = Enumerable.Range(1, count).Select(i => ((ulong)i, $"Server{i}")).ToArray();

        var lines = await SummaryAsync(GuildList(guilds));

        Assert.Contains(lines, l => l.Message == $"No default server: tools need a guildId{hint}.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_start_up_summary_warns_when_preview_mode_is_on(bool preview)
    {
        var lines = await SummaryAsync(GuildList((1, "Only")), configure: o => o.Preview = preview);

        Assert.Equal(preview, lines.Any(l => l.Level == LogLevel.Warning && l.Message.StartsWith("Preview mode (CHORDLY_PREVIEW) is on", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_start_up_summary_stays_quiet_about_the_default_when_there_is_only_one_server()
    {
        var lines = await SummaryAsync(GuildList((1, "Only")));

        Assert.DoesNotContain(lines, l => l.Message.Contains("default server", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_start_up_summary_reports_a_server_list_it_could_not_read_and_carries_on()
    {
        var lines = await SummaryAsync(FakeDiscordHandler.Error(0, "oops"), status: HttpStatusCode.InternalServerError);

        Assert.Contains(lines, l => l.Level == LogLevel.Warning && l.Message.StartsWith("Could not list the servers", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Message.StartsWith("One line is logged per tool call", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_start_up_summary_names_the_version_and_commit()
    {
        var lines = await SummaryAsync(GuildList((1, "Only")));

        Assert.Contains(lines, l => l.Level == LogLevel.Information && l.Message == $"Chordly {BuildInfo.Version} (commit {BuildInfo.Commit})");
    }
}
