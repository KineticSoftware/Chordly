using System.Net;
using Chordly.Benchmarks.Harness;

namespace Chordly.Tests.Benchmarks;

/// <summary>The benchmarks' made-up Discord gives the same answers over HTTP, in the two forms Discord sends them.</summary>
public sealed class LoopbackDiscordTests : IDisposable
{
    private const string Api = "https://discord.com/api/v10/";

    private readonly LoopbackDiscord _discord = new();
    private readonly HttpClient _http;

    public LoopbackDiscordTests() => _http = new HttpClient(_discord.Connect());

    public void Dispose()
    {
        _http.Dispose();
        _discord.Dispose();
    }

    [Theory]
    [InlineData("channels/333333333333333333", false)]
    [InlineData("guilds/444444444444444444/channels", true)]
    public async Task Long_answers_come_in_chunks_and_short_ones_with_their_length(string path, bool chunked)
    {
        using var response = await _http.GetAsync(Api + path, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);

        Assert.Equal(chunked, response.Headers.TransferEncodingChunked ?? false);
        Assert.Equal(CannedDiscord.Answer(get: true, Api + path), await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_request_with_a_body_is_read_to_its_end(bool chunked)
    {
        // A second request on the same connection would find what the first left behind.
        for (var i = 0; i < 2; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Api + "channels/333333333333333333/messages") { Content = new StringContent(new string('a', 30_000)) };
            request.Headers.TransferEncodingChunked = chunked;
            using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(MessageFixtures.One, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        }
    }
}
