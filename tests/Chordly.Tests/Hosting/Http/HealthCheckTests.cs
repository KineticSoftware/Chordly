using System.Net;
using Chordly.Hosting.Http;
using Chordly.Hosting.Settings;

namespace Chordly.Tests.Hosting.Http;

public class HealthCheckTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private static string? NoEnv(string _) => null;

    [Theory]
    [InlineData("http://127.0.0.1:8085", "http://127.0.0.1:8085/healthz")]
    [InlineData("http://127.0.0.1:8085/", "http://127.0.0.1:8085/healthz")]
    [InlineData("http://0.0.0.0:8085", "http://127.0.0.1:8085/healthz")]
    [InlineData("http://+:9000", "http://127.0.0.1:9000/healthz")]
    [InlineData("http://*:9000", "http://127.0.0.1:9000/healthz")]
    [InlineData("http://[::]:9000", "http://127.0.0.1:9000/healthz")]
    [InlineData("http://localhost:7000;http://127.0.0.1:7001", "http://localhost:7000/healthz")]
    public void The_target_is_the_first_listen_address_with_wildcards_made_loopback(string urls, string expected)
        => Assert.Equal(expected, HealthCheck.Target(urls).ToString());

    [Fact]
    public async Task A_healthy_server_gives_exit_code_0_and_is_asked_at_its_environment_address()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var error = new StringWriter();

        var code = await HealthCheck.RunAsync(CommandLineSettings.Parse([]), name => name == "CHORDLY_HTTP_URL" ? "http://0.0.0.0:8085" : null, error, handler);

        Assert.Equal(0, code);
        Assert.Equal("http://127.0.0.1:8085/healthz", Assert.Single(handler.Requests).ToString());
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public async Task An_error_status_gives_exit_code_1_and_says_why()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var error = new StringWriter();

        Assert.Equal(1, await HealthCheck.RunAsync(CommandLineSettings.Parse([]), NoEnv, error, handler));
        Assert.Contains("503", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_that_is_not_listening_gives_exit_code_1()
    {
        var handler = new Handler(_ => throw new HttpRequestException("connection refused"));
        using var error = new StringWriter();

        Assert.Equal(1, await HealthCheck.RunAsync(CommandLineSettings.Parse([]), NoEnv, error, handler));
        Assert.Contains("connection refused", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bad_arguments_give_exit_code_2()
    {
        using var error = new StringWriter();
        Assert.Equal(2, await HealthCheck.RunAsync(CommandLineSettings.Parse(["--transport", "carrier-pigeon"]), NoEnv, error));
        Assert.Contains("Unknown transport", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a-secret-token-of-some-length")]
    [InlineData("http://user:a-secret-token-of-some-length@[")]
    public async Task A_listen_address_that_could_hold_a_token_is_not_repeated(string url)
    {
        using var error = new StringWriter();

        Assert.Equal(2, await HealthCheck.RunAsync(CommandLineSettings.Parse(["--url", url]), NoEnv, error));
        Assert.Contains("is not a valid listen address", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("a-secret-token", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nowhere")]
    [InlineData("http://127.0.0.1:999999999")]
    public async Task A_mistyped_listen_address_is_repeated(string url)
    {
        using var error = new StringWriter();

        Assert.Equal(2, await HealthCheck.RunAsync(CommandLineSettings.Parse(["--url", url]), NoEnv, error));
        Assert.Contains($"'{url}' is not a valid listen address", error.ToString(), StringComparison.Ordinal);
    }
}
