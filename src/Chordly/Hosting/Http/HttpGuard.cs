using System.Net;
using System.Security.Cryptography;
using System.Text;
using Chordly.Configuration;
using Microsoft.AspNetCore.Http;

namespace Chordly.Hosting.Http;

/// <summary>
/// Decides who may use the HTTP transport. The tools can ban members and delete channels, so an open port is an open door:
/// the server listens on loopback unless told otherwise, refuses to listen anywhere else without a bearer token, only accepts
/// the Host names it expects (against DNS rebinding) and refuses browser requests from origins that were not listed.
/// </summary>
internal sealed class HttpGuard
{
    public const int MinimumTokenLength = SettingText.ShortestSecret;

    private static readonly string[] s_loopbackHosts = ["localhost", "127.0.0.1", "[::1]", "::1"];

    private readonly byte[]? _tokenHash;
    private readonly bool _toolsPageOpen;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _hosts;
    private readonly bool _checkHosts;
    private readonly HashSet<string> _origins;

    /// <summary>The guard for a server listening on a <c>;</c>-separated address list.</summary>
    /// <param name="urls">The address list the HTTP server listens on.</param>
    /// <param name="options">Who may use the server.</param>
    public HttpGuard(string urls, HttpAccessOptions options)
        : this(Addresses(urls), options)
    {
    }

    /// <summary>The guard for a server listening on these addresses.</summary>
    /// <param name="addresses">Each address the HTTP server listens on.</param>
    /// <param name="options">Who may use the server.</param>
    public HttpGuard(IReadOnlyList<string> addresses, HttpAccessOptions options)
    {
        _toolsPageOpen = options.ToolsPage;
        _tokenHash = string.IsNullOrEmpty(options.Token) ? null : SHA256.HashData(Encoding.UTF8.GetBytes(options.Token));
        _origins = new HashSet<string>(Split(options.AllowedOrigins), StringComparer.OrdinalIgnoreCase);

        // Behind a wildcard or a container address the Host is whatever the caller used, so the token is the guard there.
        var binds = BindHosts(addresses);
        if (binds.All(IsLoopbackHost))
        {
            _hosts = new HashSet<string>(s_loopbackHosts.Concat(binds).Concat(Split(options.AllowedHosts)), StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();
            _checkHosts = true;
        }
        else if (!string.IsNullOrWhiteSpace(options.AllowedHosts))
        {
            _hosts = new HashSet<string>(Split(options.AllowedHosts).Concat(binds.Where(h => !IsWildcard(h))), StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();
            _checkHosts = true;
        }
    }

    /// <summary>Why the server must not start with this address and token, or null when it may.</summary>
    /// <param name="urls">The address list the HTTP server will listen on.</param>
    /// <param name="token">The configured bearer token, or null.</param>
    /// <returns>A message saying why the server must not start, or null when it is safe to.</returns>
    public static string? StartupProblem(string urls, string? token) => StartupProblem(Addresses(urls), token);

    /// <summary>Why the server must not start with these addresses and token, or null when it may.</summary>
    /// <param name="addresses">Each address the HTTP server will listen on.</param>
    /// <param name="token">The configured bearer token, or null.</param>
    /// <returns>A message saying why the server must not start, or null when it is safe to.</returns>
    public static string? StartupProblem(IReadOnlyList<string> addresses, string? token)
    {
        var urls = string.Join(';', addresses);

        // The web server would end the process with a stack trace that repeats the text.
        if (!AreAddresses(addresses))
        {
            return $"{SettingText.Quoted(urls)} is not a valid listen address.";
        }

        if (BindHosts(addresses).TrueForAll(IsLoopbackHost) || !string.IsNullOrEmpty(token))
        {
            return null;
        }

        var shown = SettingText.CanShowAddress(urls) ? urls : "that address (not shown, in case it holds a secret)";
        return $"Refusing to listen on {shown} without CHORDLY_HTTP_TOKEN: every tool, including ban and delete, would be open to the network. " +
            $"Set CHORDLY_HTTP_TOKEN (at least {MinimumTokenLength} characters), or listen on http://127.0.0.1:<port>.";
    }

    /// <summary>The status code to answer with, or 0 when the request may go on.</summary>
    /// <param name="path">The request path.</param>
    /// <param name="host">The Host header.</param>
    /// <param name="origin">The Origin header, or null.</param>
    /// <param name="authorization">The Authorization header, or null.</param>
    /// <returns>0 when the request may continue, or the HTTP status to refuse it with (401 or 403).</returns>
    public int Check(string path, string? host, string? origin, string? authorization)
    {
        // A health check carries no data, and container probes cannot send a token.
        if (path.Equals("/healthz", StringComparison.Ordinal))
        {
            return 0;
        }

        if (_checkHosts && !_hosts.Contains(HostSpan(host)))
        {
            return StatusCodes.Status403Forbidden;
        }

        if (!string.IsNullOrEmpty(origin) && !_origins.Contains(origin))
        {
            return StatusCodes.Status403Forbidden;
        }

        // The tools page is metadata only and a browser cannot send a bearer header, so it needs no token (the Host and Origin checks above still apply).
        if (_toolsPageOpen && path.Equals(ToolsPage.Path, StringComparison.Ordinal))
        {
            return 0;
        }

        return _tokenHash is null || BearerMatches(authorization) ? 0 : StatusCodes.Status401Unauthorized;
    }

    /// <summary>Whether the Authorization header carries the configured bearer token, compared in constant time.</summary>
    /// <param name="authorization">The Authorization header, or null.</param>
    /// <returns>True when it matches.</returns>
    private bool BearerMatches(string? authorization)
    {
        const string Scheme = "Bearer ";
        if (authorization is null || !authorization.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Compare hashes so the comparison takes the same time whatever the length or content of the guess.
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        var candidate = authorization.AsSpan(Scheme.Length).Trim();
        Span<byte> bytes = candidate.Length <= 512 ? stackalloc byte[candidate.Length * 3] : new byte[Encoding.UTF8.GetMaxByteCount(candidate.Length)];
        var written = Encoding.UTF8.GetBytes(candidate, bytes);
        SHA256.HashData(bytes[..written], hash);
        return CryptographicOperations.FixedTimeEquals(hash, _tokenHash);
    }

    /// <summary>Whether every address in the list is a loopback address.</summary>
    /// <param name="urls">The address list the HTTP server will listen on.</param>
    /// <returns>True when the server listens on this machine only.</returns>
    internal static bool IsLoopbackBind(string urls) => BindHosts(Addresses(urls)).TrueForAll(IsLoopbackHost);

    /// <summary>
    /// Everything the server will listen on: the launch address, and any Kestrel endpoint in the configuration, which would
    /// take its place.
    /// </summary>
    /// <param name="urls">The launch address list.</param>
    /// <param name="configuration">The server's configuration.</param>
    /// <returns>Each address for the guard to judge.</returns>
    internal static List<string> ListenAddresses(string urls, IConfiguration configuration)
    {
        List<string> addresses = [.. Addresses(urls)];
        foreach (var endpoint in configuration.GetSection("Kestrel:Endpoints").GetChildren())
        {
            // The web server reads an endpoint's Url as one address, so it is not split.
            if (endpoint["Url"] is { Length: > 0 } url)
            {
                addresses.Add(url);
            }
        }

        return addresses;
    }

    /// <summary>The launch list split as the web server splits it: on <c>;</c>, with nothing trimmed.</summary>
    /// <param name="urls">The <c>;</c>-separated address list.</param>
    /// <returns>The addresses.</returns>
    private static string[] Addresses(string urls) => urls.Split(';', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Whether every address in the list is one the web server can read.</summary>
    /// <param name="addresses">The addresses.</param>
    /// <returns>True when there is one and each has a scheme and a host.</returns>
    private static bool AreAddresses(IReadOnlyList<string> addresses)
    {
        try
        {
            return BindHosts(addresses).Count > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the web server binds this machine only for a host: it does for <c>localhost</c> and a loopback IP address, and
    /// binds every address for any other name.
    /// </summary>
    /// <param name="host">The host name or IP address, as the web server reads it.</param>
    /// <returns>True for a loopback host.</returns>
    private static bool IsLoopbackHost(string host)
        => host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));

    /// <summary>Whether a host means "every address" (an empty host, <c>*</c>, <c>+</c>, 0.0.0.0 or ::).</summary>
    /// <param name="host">The host name or IP address.</param>
    /// <returns>True for a wildcard.</returns>
    private static bool IsWildcard(string host) => host is "" or "*" or "+" || (IPAddress.TryParse(host.Trim('[', ']'), out var ip) && (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)));

    /// <summary>The host part of each address (Kestrel also accepts <c>*</c> and <c>+</c> wildcards).</summary>
    /// <param name="addresses">The addresses.</param>
    /// <returns>The hosts.</returns>
    /// <exception cref="FormatException">An address cannot be read.</exception>
    private static List<string> BindHosts(IReadOnlyList<string> addresses)
    {
        List<string> hosts = new(addresses.Count);
        foreach (var address in addresses)
        {
            // Read with the web server's own parser: a reading of our own could see loopback where it binds every address.
            hosts.Add(BindingAddress.Parse(address).Host);
        }

        return hosts;
    }

    /// <summary>The host without its port; an IPv6 literal keeps its brackets.</summary>
    /// <param name="hostHeader">The Host header, or null.</param>
    /// <returns>The host name, or empty text.</returns>
    private static string HostName(string? hostHeader) => HostSpan(hostHeader).ToString();

    /// <summary>The host without its port, as a view of the header so no new text is made; an IPv6 literal keeps its brackets.</summary>
    /// <param name="hostHeader">The Host header, or null.</param>
    /// <returns>The host name, or an empty span.</returns>
    private static ReadOnlySpan<char> HostSpan(string? hostHeader)
    {
        if (string.IsNullOrEmpty(hostHeader))
        {
            return default;
        }

        var header = hostHeader.AsSpan();
        if (header[0] == '[')
        {
            var close = header.IndexOf(']');
            return close < 0 ? header : header[..(close + 1)];
        }

        var colon = header.LastIndexOf(':');
        return colon < 0 ? header : header[..colon];
    }

    /// <summary>Splits a list on a separator into trimmed, non-empty parts.</summary>
    /// <param name="list">The text to split, or null.</param>
    /// <param name="separator">The separator character.</param>
    /// <returns>The parts.</returns>
    private static string[] Split(string? list, char separator = ',')
        => (list ?? string.Empty).Split(separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}

internal static partial class HttpGuardLog
{
    [LoggerMessage(EventId = 20, Level = LogLevel.Warning, Message = "Refused {Method} {Path} from {Remote} with {Status} ({Why})")]
    private static partial void Refused(ILogger logger, string method, string? path, string? remote, int status, string why);

    /// <summary>Logs a refused request with the reason that goes with its status code.</summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="path">The request path.</param>
    /// <param name="remote">The caller's address.</param>
    /// <param name="status">The status the request was refused with.</param>
    public static void Refused(ILogger logger, string method, string? path, string? remote, int status)
        => Refused(logger, method, path, remote, status, status switch
        {
            StatusCodes.Status401Unauthorized => "missing or wrong bearer token",
            StatusCodes.Status403Forbidden => "origin or host not allowed",
            _ => "request not allowed",
        });
}
