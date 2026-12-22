using System.Net;
using Chordly.Images;
using ModelContextProtocol;

namespace Chordly.Tests.Images;

/// <summary>Reading emoji and sticker images from a data URI or a public address.</summary>
public class RemoteImageTests
{
    // A 1x1 PNG.
    private const string PngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    [Theory]
    [InlineData("data:image/png,AAAA", "Invalid data URI")]
    [InlineData("data:image/png;base64,@@@@", "not valid base64")]
    [InlineData("!!!!", "not valid base64")]
    public void A_bad_image_text_is_refused_with_a_plain_message(string text, string expected)
    {
        var ex = Assert.Throws<McpException>(() => RemoteImage.Decode(text, 256 * 1024, "emojis"));

        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("192.0.2.5", false)]
    [InlineData("198.51.100.5", false)]
    [InlineData("203.0.113.5", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:a00:1::1", false)]
    [InlineData("::10.0.0.1", false)]
    [InlineData("64:ff9b::808:808", true)]
    [InlineData("2002:808:808::1", true)]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    public void Only_public_addresses_are_allowed_for_downloads(string address, bool expected)
    {
        Assert.Equal(expected, RemoteImage.IsPublic(IPAddress.Parse(address)));
    }

    [Fact]
    public async Task A_url_download_uses_the_response_and_refuses_redirects_and_oversize_bodies()
    {
        using StubHandler ok = new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Convert.FromBase64String(PngBase64)) });
        var image = await RemoteImage.LoadAsync(null, "https://example.com/a.png", ok, TestContext.Current.CancellationToken);
        Assert.Equal(NetCord.ImageFormat.Png, image.Format);

        using StubHandler redirect = new(_ => new HttpResponseMessage(HttpStatusCode.Found));
        var ex = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => RemoteImage.LoadAsync(null, "https://example.com/a.png", redirect, TestContext.Current.CancellationToken));
        Assert.Contains("Redirects are not followed", ex.Message, StringComparison.Ordinal);

        using StubHandler big = new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[400 * 1024]) });
        var tooBig = await Assert.ThrowsAsync<ModelContextProtocol.McpException>(() => RemoteImage.LoadAsync(null, "https://example.com/a.png", big, TestContext.Current.CancellationToken));
        Assert.Contains("256 KB", tooBig.Message, StringComparison.Ordinal);
    }
}
