using Chordly.Configuration;
using Microsoft.Extensions.Configuration;
using Chordly.Hosting.Http;
using Chordly.Hosting.Settings;
using Chordly.Tests.Support;
using Microsoft.Extensions.Logging;

namespace Chordly.Tests.Hosting.Http;

public class HttpGuardTests
{
    private const string Token = "0123456789abcdef-secret";

    private const string Loopback = "http://127.0.0.1:8085";

    private static HttpGuard Guard(string urls = Loopback, string? token = null, string? origins = null, string? hosts = null)
        => new(urls, new HttpAccessOptions { Token = token, AllowedOrigins = origins, AllowedHosts = hosts });

    [Theory]
    [InlineData("http://127.0.0.1:8085", true)]
    [InlineData("http://localhost:8085", true)]
    [InlineData("http://[::1]:8085", true)]
    [InlineData("http://127.0.0.1:1;http://localhost:2", true)]
    [InlineData("http://0.0.0.0:8085", false)]
    [InlineData("http://*:8085", false)]
    [InlineData("http://+:8085", false)]
    [InlineData("http://[::]:8085", false)]
    [InlineData("http://192.168.1.5:8085", false)]
    [InlineData("http://mcp.example.com", false)]
    [InlineData("http://127.0.0.1:1;http://0.0.0.0:2", false)]
    public void Only_loopback_addresses_count_as_local(string urls, bool loopback)
        => Assert.Equal(loopback, HttpGuard.IsLoopbackBind(urls));

    // The web server reads each of these as a host that is neither localhost nor an IP address, and then binds every address.
    [Theory]
    [InlineData("http://127.0.0.1:")]
    [InlineData("http://localhost:")]
    [InlineData("http://127.0.0.1:80a")]
    [InlineData("http://[127.0.0.1]:8085")]
    public void An_address_the_web_server_binds_everywhere_is_not_local(string urls)
    {
        Assert.False(HttpGuard.IsLoopbackBind(urls));
        Assert.NotNull(HttpGuard.StartupProblem(urls, null));
    }

    [Theory]
    [InlineData("localhost:8085")]
    [InlineData("http://")]
    [InlineData("http://127.0.0.1:1;nowhere")]
    public void An_address_the_web_server_cannot_read_is_refused_even_with_a_token(string urls)
        => Assert.Contains("is not a valid listen address", HttpGuard.StartupProblem(urls, Token), StringComparison.Ordinal);

    // The web server splits the launch list without trimming, and reads an endpoint's Url as one address.
    [Theory]
    [InlineData("http://localhost ;http://127.0.0.1:5001", null)]
    [InlineData("http://127.0.0.1:5001", "http://127.0.0.1:5000;http://localhost:5001")]
    [InlineData("http://127.0.0.1:5001", "http://localhost ")]
    public void An_address_is_judged_exactly_as_the_web_server_splits_it(string urls, string? endpoint)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new("Kestrel:Endpoints:a:Url", endpoint)]).Build();

        Assert.NotNull(HttpGuard.StartupProblem(HttpGuard.ListenAddresses(urls, configuration), null));
    }

    [Fact]
    public void A_configured_endpoint_is_judged_with_the_launch_address()
    {
        var configuration = new ConfigurationBuilder().AddCommandLine(["--Kestrel:Endpoints:a:Url=http://0.0.0.0:9000", "--Kestrel:Endpoints:b:Protocols=Http1"]).Build();

        var listen = HttpGuard.ListenAddresses(Loopback, configuration);

        Assert.Equal([Loopback, "http://0.0.0.0:9000"], listen);
        Assert.NotNull(HttpGuard.StartupProblem(listen, null));
        Assert.Equal([Loopback], HttpGuard.ListenAddresses(Loopback, new ConfigurationBuilder().Build()));
    }

    [Fact]
    public void A_network_address_without_a_token_refuses_to_start()
    {
        Assert.NotNull(HttpGuard.StartupProblem("http://0.0.0.0:8085", null));
        Assert.NotNull(HttpGuard.StartupProblem("http://0.0.0.0:8085", ""));
        Assert.Null(HttpGuard.StartupProblem("http://0.0.0.0:8085", Token));
        Assert.Null(HttpGuard.StartupProblem(Loopback, null));
    }

    [Theory]
    [InlineData("a-short-one", "'a-short-one' is not a valid listen address.")]
    [InlineData("a-secret-token-of-some-length", "(not shown, in case it is a token) is not a valid listen address.")]
    public void An_address_without_a_scheme_is_refused_before_the_web_server_repeats_it(string urls, string problem)
        => Assert.Equal(problem, HttpGuard.StartupProblem(urls, Token));

    [Fact]
    public void An_address_with_a_user_name_is_not_repeated()
    {
        var problem = HttpGuard.StartupProblem("http://user:a-secret-token@0.0.0.0:8085", null);

        Assert.StartsWith("Refusing to listen on that address", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("a-secret-token", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Loopback_without_a_token_accepts_local_hosts_only()
    {
        var guard = Guard();

        Assert.Equal(0, guard.Check("/mcp", "127.0.0.1:8085", null, null));
        Assert.Equal(0, guard.Check("/mcp", "localhost:8085", null, null));
        Assert.Equal(0, guard.Check("/mcp", "[::1]:8085", null, null));
        Assert.Equal(403, guard.Check("/mcp", "evil.example.com", null, null)); // DNS rebinding
        Assert.Equal(403, guard.Check("/mcp", null, null, null));
    }

    [Fact]
    public void A_browser_origin_is_refused_unless_it_was_listed()
    {
        Assert.Equal(403, Guard().Check("/mcp", "127.0.0.1:8085", "https://evil.example.com", null));
        Assert.Equal(0, Guard(origins: "https://app.example.com").Check("/mcp", "127.0.0.1:8085", "https://APP.example.com", null));
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("", 401)]
    [InlineData("Bearer ", 401)]
    [InlineData("Bearer wrong", 401)]
    [InlineData("Basic 0123456789abcdef-secret", 401)]
    [InlineData("Bearer 0123456789abcdef-secrex", 401)]
    [InlineData("Bearer 0123456789abcdef-secret", 0)]
    [InlineData("bearer 0123456789abcdef-secret", 0)]
    public void With_a_token_only_the_matching_bearer_gets_in(string? authorization, int expected)
        => Assert.Equal(expected, Guard(token: Token).Check("/mcp", "127.0.0.1:8085", null, authorization));

    [Fact]
    public void The_tools_page_needs_no_token_but_still_gets_the_host_and_origin_checks()
    {
        var guard = Guard(token: Token);

        Assert.Equal(0, guard.Check("/tools", "127.0.0.1:8085", null, null));
        Assert.Equal(403, guard.Check("/tools", "evil.example.com", null, null));
        Assert.Equal(403, guard.Check("/tools", "127.0.0.1:8085", "https://evil.example.com", null));
        Assert.Equal(401, guard.Check("/mcp", "127.0.0.1:8085", null, null));
        Assert.Equal(401, guard.Check("/tools/anything-else", "127.0.0.1:8085", null, null));
    }

    [Fact]
    public void With_the_tools_page_off_it_needs_the_token_like_everything_else()
    {
        var guard = new HttpGuard(Loopback, new HttpAccessOptions { Token = Token, ToolsPage = false });

        Assert.Equal(401, guard.Check("/tools", "127.0.0.1:8085", null, null));
        Assert.Equal(0, guard.Check("/tools", "127.0.0.1:8085", null, "Bearer " + Token));
    }

    [Fact]
    public void On_a_network_address_the_tools_page_is_open_to_any_host_name_but_nothing_else_is()
    {
        var guard = Guard("http://0.0.0.0:8085", Token);

        Assert.Equal(0, guard.Check("/tools", "mcp.example.com", null, null));
        Assert.Equal(401, guard.Check("/mcp", "mcp.example.com", null, null));
    }

    [Fact]
    public void The_health_check_needs_neither_token_nor_host()
        => Assert.Equal(0, Guard(token: Token).Check("/healthz", "anything", null, null));

    [Fact]
    public void On_a_network_address_the_token_is_the_guard_and_any_host_name_is_fine()
    {
        var guard = Guard("http://0.0.0.0:8085", Token);

        Assert.Equal(0, guard.Check("/mcp", "mcp.internal:8085", null, "Bearer " + Token));
        Assert.Equal(401, guard.Check("/mcp", "mcp.internal:8085", null, null));
    }

    [Fact]
    public void Allowed_hosts_narrow_a_network_address_to_the_names_listed()
    {
        var guard = Guard("http://0.0.0.0:8085", Token, hosts: "mcp.example.com");

        Assert.Equal(0, guard.Check("/mcp", "mcp.example.com", null, "Bearer " + Token));
        Assert.Equal(403, guard.Check("/mcp", "other.example.com", null, "Bearer " + Token));
    }

    [Fact]
    public void A_short_token_is_rejected_by_the_options_check()
    {
        var result = new ChordlyOptionsValidator().Validate(null, new ChordlyOptions { Token = "t", Http = new HttpAccessOptions { Token = "short" } });
        Assert.True(result.Failed);
        Assert.Contains("CHORDLY_HTTP_TOKEN", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(401, "missing or wrong bearer token")]
    [InlineData(403, "origin or host not allowed")]
    [InlineData(400, "request not allowed")]
    public void A_refused_http_request_is_logged_with_the_reason(int status, string why)
    {
        CapturedLogs logs = new();
        var logger = logs.CreateLogger("test");

        HttpGuardLog.Refused(logger, "POST", "/mcp", "203.0.113.9", status);

        var line = Assert.Single(logs.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains($"with {status} ({why})", line.Message, StringComparison.Ordinal);
    }
}
