using System.Buffers;
using System.Net.Sockets;
using System.Net;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Images;

/// <summary>
/// Gets the image for a new custom emoji from base64 text or an https address. Because the address comes from a tool
/// argument, the download refuses private, loopback and link-local addresses (checked on the address actually connected
/// to, so DNS tricks cannot get around it), does not follow redirects, and stops at the 256 KB Discord allows.
/// </summary>
internal static class RemoteImage
{
    internal const int MaxBytes = 256 * 1024;

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(15);

    /// <summary>The error for an image over the limit Discord allows.</summary>
    /// <param name="maxBytes">The largest size allowed.</param>
    /// <param name="what">What the image is for, named in the message.</param>
    /// <returns>The exception to throw.</returns>
    private static McpException TooLarge(int maxBytes, string what) => new($"The image is larger than the {maxBytes / 1024} KB Discord allows for {what}.");

    // One client for the life of the process: the handler is the connection pool, and building it per download allocated
    // a pool and tore it down each time. The pool's connections are recycled so a changed DNS answer is looked up again.
    private static readonly Lazy<HttpClient> s_client = new(() => new HttpClient(CreateGuardedHandler()) { Timeout = s_timeout });

    /// <summary>Loads the image for a custom emoji from a base64 or data-URI value or from an https URL, and checks it is a supported format.</summary>
    /// <param name="image">The base64 or data-URI text, or null.</param>
    /// <param name="imageUrl">An https URL to download, or null.</param>
    /// <param name="handler">The HTTP handler to use (tests give their own), or null for the guarded default.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The detected image.</returns>
    public static async Task<ImageProperties> LoadAsync(string? image, string? imageUrl, HttpMessageHandler? handler, CancellationToken cancellationToken)
    {
        var bytes = await LoadBytesAsync(image, imageUrl, handler, MaxBytes, "custom emoji", cancellationToken);
        try
        {
            return new ImageProperties(ImageLoader.Detect(bytes, "The emoji image"), bytes);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    /// <summary>The bytes of an image given as base64 or an https address, at most <paramref name="maxBytes"/> (named <paramref name="what"/> in messages).</summary>
    /// <param name="image">The base64 or data-URI text, or null.</param>
    /// <param name="imageUrl">An https URL to download, or null.</param>
    /// <param name="handler">The HTTP handler to use (tests give their own), or null for the guarded default.</param>
    /// <param name="maxBytes">The largest size allowed.</param>
    /// <param name="what">What the image is for, used in error messages.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="imageName">The tool parameter that holds the base64 text, named in error messages.</param>
    /// <param name="urlName">The tool parameter that holds the address, named in error messages.</param>
    /// <returns>The image bytes.</returns>
    public static async Task<byte[]> LoadBytesAsync(
        string? image, string? imageUrl, HttpMessageHandler? handler, int maxBytes, string what, CancellationToken cancellationToken, string imageName = "image", string urlName = "imageUrl")
    {
        var bytes = (Given(image), Given(imageUrl)) switch
        {
            ({ } text, null) => Decode(text, maxBytes, what),
            (null, { } address) => await DownloadAsync(address, handler, maxBytes, what, urlName, cancellationToken),
            (null, null) => throw new McpException($"Either {imageName} (base64) or {urlName} (an https link) must be provided."),
            _ => throw new McpException($"Provide only one of {imageName} (base64) or {urlName}, not both."),
        };
        return bytes.Length > maxBytes
            ? throw new McpException($"The image is {bytes.Length / 1024} KB; Discord allows {what} up to {maxBytes / 1024} KB. Compress or resize it.")
            : bytes;
    }

    /// <summary>An argument, or null when it was left out or blank.</summary>
    /// <param name="value">What the caller gave.</param>
    /// <returns>The value unchanged, or null.</returns>
    private static string? Given(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Decodes base64 or a base64 data URI and checks the size.</summary>
    /// <param name="text">The base64 text or data URI.</param>
    /// <param name="maxBytes">The largest size allowed.</param>
    /// <param name="what">What the image is for, used in error messages.</param>
    /// <returns>The decoded bytes.</returns>
    internal static byte[] Decode(string text, int maxBytes, string what)
    {
        var data = text.Trim();
        if (data.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var comma = data.IndexOf(',', StringComparison.Ordinal);
            if (comma < 0 || !data[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase))
            {
                throw new McpException("Invalid data URI. Expected data:image/png;base64,<data>.");
            }

            data = data[(comma + 1)..];
        }

        // The decoded size is checked afterwards; refuse absurd inputs before allocating for them.
        if (data.Length > (maxBytes * 4 / 3) + 1024)
        {
            throw TooLarge(maxBytes, what);
        }

        try
        {
            return Convert.FromBase64String(data);
        }
        catch (FormatException ex)
        {
            throw new McpException("The image is not valid base64.", ex);
        }
    }

    /// <summary>Downloads an https URL with a time limit and a size limit, refusing addresses that are not public.</summary>
    /// <param name="url">The https URL.</param>
    /// <param name="handler">The HTTP handler to use, or null for the guarded default.</param>
    /// <param name="maxBytes">The largest size allowed.</param>
    /// <param name="what">What the image is for, used in error messages.</param>
    /// <param name="urlName">The tool parameter that holds the address, named in error messages.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The downloaded bytes.</returns>
    private static async Task<byte[]> DownloadAsync(string url, HttpMessageHandler? handler, int maxBytes, string what, string urlName, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host))
        {
            throw new McpException($"{urlName} must be an absolute https URL.");
        }

        // Tests pass their own handler; production uses the shared, address-guarded client.
        using var testClient = handler is null ? null : new HttpClient(handler, disposeHandler: false) { Timeout = s_timeout };
        var http = testClient ?? s_client.Value;
        try
        {
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new McpException($"The image URL returned HTTP {(int)response.StatusCode}.{(response.StatusCode is >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest ? " Redirects are not followed; use the final address." : string.Empty)}");
            }

            if (response.Content.Headers.ContentLength > maxBytes)
            {
                throw TooLarge(maxBytes, what);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

            // One pooled buffer one byte larger than the limit: reading it full means the body is too big.
            var buffer = ArrayPool<byte>.Shared.Rent(maxBytes + 1);
            try
            {
                var length = 0;
                int read;
                while (length <= maxBytes && (read = await stream.ReadAsync(buffer.AsMemory(length, maxBytes + 1 - length), cancellationToken)) > 0)
                {
                    length += read;
                }

                return length > maxBytes
                    ? throw TooLarge(maxBytes, what)
                    : buffer.AsSpan(0, length).ToArray();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new McpException($"Could not download the image: {ex.InnerException?.Message ?? ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new McpException("Downloading the image timed out.", ex);
        }
    }

    /// <summary>An HTTP handler that does not follow redirects or use a proxy and refuses to connect to non-public addresses.</summary>
    /// <returns>The handler.</returns>
    private static SocketsHttpHandler CreateGuardedHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectTimeout = s_timeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = async (context, token) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, token);
            var allowed = Array.FindAll(addresses, IsPublic);
            if (allowed.Length == 0)
            {
                throw new HttpRequestException("The address is private or internal, which is not allowed.");
            }

            Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    /// <summary>True for an address on the public internet: not loopback, private, link-local, shared, documentation, benchmarking or multicast, and not an IPv6 form that embeds such an IPv4 address.</summary>
    /// <param name="address">The address a download would connect to.</param>
    /// <returns>True when the address is not private, loopback, link-local or otherwise internal.</returns>
    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.None))
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out var written))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return IsPublicV4(bytes[..written]);
        }

        if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6UniqueLocal || address.IsIPv6Teredo)
        {
            return false;
        }

        // 64:ff9b::/96 (NAT64) and ::/96 (IPv4-compatible) carry an IPv4 address in the last four bytes; 2002::/16 (6to4) in bytes 2 to 5.
        if (bytes[..12].SequenceEqual(s_nat64Prefix) || !bytes[..12].ContainsAnyExcept((byte)0))
        {
            return IsPublicV4(bytes[12..16]);
        }

        return !(bytes[0] == 0x20 && bytes[1] == 0x02) || IsPublicV4(bytes[2..6]);
    }

    private static ReadOnlySpan<byte> s_nat64Prefix => [0x00, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>Whether an IPv4 address is outside the private, loopback, link-local, shared and reserved ranges.</summary>
    /// <param name="b">The four address bytes.</param>
    /// <returns>True for a public address.</returns>
    private static bool IsPublicV4(ReadOnlySpan<byte> b)
        => !(b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] is >= 64 and <= 127)
            || (b[0] == 198 && b[1] is 18 or 19)
            || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
            || (b[0] == 192 && b[1] == 88 && b[2] == 99)
            || (b[0] == 198 && b[1] == 51 && b[2] == 100)
            || (b[0] == 203 && b[1] == 0 && b[2] == 113)
            || b[0] == 0
            || b[0] >= 224);
}
