using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace Chordly.Tests.Live;

/// <summary>Talks to a server the live run has started over HTTP, always on this machine.</summary>
internal static partial class LiveHttp
{
    /// <summary>The start of the line in which a server says where it listens.</summary>
    public const string Listening = "Now listening on: ";

    /// <summary>A bearer token for one server of one run. It must not be printed.</summary>
    /// <returns>The token.</returns>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    /// <summary>What a server that listens over HTTP is started with, on a free port of this machine only.</summary>
    /// <param name="token">The bearer token it asks for.</param>
    /// <returns>The settings.</returns>
    public static (string Name, string? Value)[] Settings(string token) =>
    [
        ("CHORDLY_TRANSPORT", "http"),
        ("CHORDLY_HTTP_URL", "http://127.0.0.1:0"),
        ("CHORDLY_HTTP_TOKEN", token),
        ("CHORDLY_HTTP_TOKEN_FILE", null),
        ("CHORDLY_HTTP_ALLOWED_HOSTS", null),
        ("CHORDLY_HTTP_ALLOWED_ORIGINS", null),
    ];

    /// <summary>The address in the line in which a server says where it listens.</summary>
    /// <param name="line">The line, or null when the server wrote none.</param>
    /// <returns>The address, or null.</returns>
    public static Uri? AddressIn(string? line)
        => line is not null && Address().Match(line) is { Success: true } found ? new Uri(found.Groups[1].Value) : null;

    /// <summary>Connects an MCP client.</summary>
    /// <param name="address">Where the server listens.</param>
    /// <param name="token">Its bearer token.</param>
    /// <returns>The client; the caller disposes of it.</returns>
    public static Task<McpClient> ConnectAsync(Uri address, string token)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(address, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
            }),
            cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>What the server answers to a call with this token, or with none.</summary>
    /// <param name="address">Where the server listens.</param>
    /// <param name="token">The bearer token, or null to send none.</param>
    /// <returns>The status.</returns>
    public static async Task<HttpStatusCode> StatusAsync(Uri address, string? token)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, "/mcp"))
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    /// <summary>Waits until a server answers that it is healthy.</summary>
    /// <param name="address">Where the server listens.</param>
    /// <param name="limit">How long to wait.</param>
    /// <returns>Whether it did.</returns>
    public static async Task<bool> HealthyAsync(Uri address, TimeSpan limit)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            try
            {
                using var response = await http.GetAsync(new Uri(address, "/healthz"), TestContext.Current.CancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return true;
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                // Not up yet.
            }

            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
        while (watch.Elapsed < limit);
        return false;
    }

    [GeneratedRegex(@"Now listening on: (http://127\.0\.0\.1:\d+)")]
    private static partial Regex Address();
}
