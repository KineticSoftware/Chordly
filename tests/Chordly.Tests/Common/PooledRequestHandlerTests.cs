using System.Buffers;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Chordly.Benchmarks.Harness;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Common;

/// <summary>Each case that NetCord's own handler has too runs through both, so that this one keeps its behaviour.</summary>
public class PooledRequestHandlerTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_is_read_whole_before_it_is_handed_on(bool pooled)
    {
        var body = new Body("""{"id":"5"}""");
        using var handler = Create(pooled, _ => Ok(body));
        using var request = Get();

        using var response = await handler.SendAsync(request, Cancel);

        // So a connection is free again even when NetCord drops the answer.
        Assert.True(body.AtEnd);
        Assert.Equal("""{"id":"5"}""", await response.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task A_good_answer_stays_in_the_memory_it_was_read_into()
    {
        var body = new Body("""{"id":"5"}""");
        using var handler = Create(pooled: true, _ => Ok(body));
        using var request = Get();

        using var response = await handler.SendAsync(request, Cancel);

        Assert.IsType<PooledStream>(await response.Content.ReadAsStreamAsync(Cancel));
        Assert.True(body.Disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_without_a_body_is_empty(bool pooled)
    {
        using var handler = Create(pooled, _ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var request = Get();

        using var response = await handler.SendAsync(request, Cancel);

        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Cancel));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NetCord_can_tell_an_empty_answer_by_its_length(bool pooled)
    {
        var added = false;
        using var handler = Create(pooled, _ => added
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : Ok(new Body("""{"user":{"id":"5","username":"new","discriminator":"0","global_name":null,"avatar":null},"roles":[],"joined_at":"2026-01-01T00:00:00Z","deaf":false,"mute":false,"flags":0}""")));
        using var client = new RestClient(new BotToken(Support.FakeDiscordHandler.Token), new RestClientConfiguration { RequestHandler = handler });

        // Discord answers with the member, or with nothing when they were there already.
        Assert.Equal(5UL, (await client.AddGuildUserAsync(1, 5, new GuildUserProperties("token"), cancellationToken: Cancel))?.Id);
        added = true;
        Assert.Null(await client.AddGuildUserAsync(1, 5, new GuildUserProperties("token"), cancellationToken: Cancel));
    }

    [Fact]
    public async Task A_length_that_is_given_is_used_and_a_response_gives_its_memory_back()
    {
        const int Length = 300_000;
        var body = new Body(new string('a', Length));
        using var handler = Create(pooled: true, _ =>
        {
            var response = Ok(body);
            response.Content.Headers.ContentLength = Length;
            return response;
        });
        using var request = Get();

        var response = await handler.SendAsync(request, Cancel);

        // One read for the answer and one for its end: no smaller buffer came first.
        Assert.Equal(2, body.Reads);
        response.Dispose();
        var next = ArrayPool<byte>.Shared.Rent(Length);
        Assert.Same(body.Array, next);
        ArrayPool<byte>.Shared.Return(next);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_error_keeps_its_headers_and_body(bool pooled)
    {
        using var handler = Create(pooled, _ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("""{"code":50013,"message":"Missing Permissions"}""", Encoding.UTF8, "application/json"),
        });
        using var client = new RestClient(new BotToken(Support.FakeDiscordHandler.Token), new RestClientConfiguration { RequestHandler = handler });

        var error = await Assert.ThrowsAsync<RestException>(() => client.GetCurrentUserAsync(cancellationToken: Cancel));

        // NetCord reads the body only when the headers say that it is JSON.
        Assert.Equal(50013, error.Error?.Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_rate_limit_is_waited_out_and_the_request_sent_again(bool pooled)
    {
        var dropped = new Body("""{"message":"You are being rate limited.","retry_after":0.01,"global":false}""");
        var requests = 0;
        using var handler = Create(pooled, _ =>
        {
            if (requests++ > 0)
            {
                return Ok(new Body("""{"id":"5","username":"bot","discriminator":"0","global_name":null,"avatar":null}"""));
            }

            var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StreamContent(dropped) };
            limited.Headers.Add("x-ratelimit-scope", "shared");
            limited.Headers.Add("Retry-After", "0");
            return limited;
        });
        using var client = new RestClient(new BotToken(Support.FakeDiscordHandler.Token), new RestClientConfiguration { RequestHandler = handler });

        var user = await client.GetCurrentUserAsync(cancellationToken: Cancel);

        Assert.Equal(5UL, user.Id);
        Assert.Equal(2, requests);
        Assert.True(dropped.AtEnd);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_connection_lost_in_the_middle_of_an_answer_fails_the_request(bool pooled)
    {
        var body = new Body("""{"id":"5"}""") { Then = _ => throw new HttpIOException(HttpRequestError.ResponseEnded) };
        using var handler = Create(pooled, _ => Ok(body));
        using var request = Get();

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => handler.SendAsync(request, Cancel));

        Assert.Equal("Error while copying content to a stream.", error.Message);
        Assert.Equal(HttpRequestError.ResponseEnded, error.HttpRequestError);
        Assert.IsType<HttpIOException>(error.InnerException);
        Assert.True(body.Disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelling_stops_an_answer_that_is_still_arriving(bool pooled)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var body = new Body("""{"id":"5"}""");
        body.Then = async token =>
        {
            await cancel.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
        };
        using var handler = Create(pooled, _ => Ok(body));
        using var request = Get();

        // The limit is only there so that a read that is not cancelled fails instead of hanging.
        await Assert.ThrowsAsync<TaskCanceledException>(() => handler.SendAsync(request, cancel.Token).WaitAsync(TimeSpan.FromSeconds(30), Cancel));

        Assert.True(body.Disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_time_limit_covers_the_body(bool pooled)
    {
        var body = new Body("""{"id":"5"}""");
        var limited = false;
        body.Then = token =>
        {
            limited = token.CanBeCanceled;
            return Task.CompletedTask;
        };
        using var handler = Create(pooled, _ => Ok(body));
        using var request = Get();

        // The call cannot be cancelled, so a token that can be is HttpClient's own, for its limit of 100 seconds.
#pragma warning disable xUnit1051 // Without a token on purpose.
        using var response = await handler.SendAsync(request);
#pragma warning restore xUnit1051

        Assert.True(limited);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Requests_carry_the_default_headers_and_may_use_a_newer_http(bool pooled)
    {
        HttpRequestMessage? sent = null;
        using var handler = Create(pooled, message =>
        {
            sent = message;
            return Ok(new Body("{}"));
        });
        handler.AddDefaultHeader("Authorization", ["Bot abc"]);
        using var request = Get();

        using var response = await handler.SendAsync(request, Cancel);

        Assert.Equal("Bot abc", sent!.Headers.Authorization?.ToString());
        Assert.Equal(HttpVersionPolicy.RequestVersionOrHigher, sent.VersionPolicy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Disposing_it_closes_the_connections(bool pooled)
    {
        var network = new Network(_ => Ok(new Body("{}")));

        (pooled ? new PooledRequestHandler(network) : (IRestRequestHandler)new RestRequestHandler(network)).Dispose();

        Assert.True(network.Disposed);
    }

    [Fact]
    public async Task Over_a_real_connection_NetCord_and_the_raw_reader_get_whole_answers()
    {
        using var discord = new LoopbackDiscord();
        using var rest = discord.CreateClient(static network => new PooledRequestHandler(network));

        // Twice, so that the second answers come over connections and through memory that were used before.
        for (var i = 0; i < 2; i++)
        {
            var channels = await rest.GetGuildChannelsAsync(Fixtures.GuildId, cancellationToken: Cancel);
            using var raw = await RawRest.GetGuildListAsync(rest, $"/guilds/{Fixtures.GuildId}/channels", new(Fixtures.GuildId), Cancel);

            Assert.Equal(500, channels.Count);
            Assert.Equal(channels.Select(c => c.Id.ToString()), raw.Root.EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        }

        Assert.Equal(Fixtures.ChannelId, (await rest.GetChannelAsync(Fixtures.ChannelId, cancellationToken: Cancel)).Id);
        Assert.Equal(Fixtures.MessageId, (await rest.SendMessageAsync(Fixtures.ChannelId, new MessageProperties { Content = "hello" }, cancellationToken: Cancel)).Id);
    }

    private static IRestRequestHandler Create(bool pooled, Func<HttpRequestMessage, HttpResponseMessage> answer)
        => pooled ? new PooledRequestHandler(new Network(answer)) : new RestRequestHandler(new Network(answer));

    private static HttpRequestMessage Get() => new(HttpMethod.Get, "https://discord.com/api/v10/users/@me");

    private static HttpResponseMessage Ok(Stream body)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
        response.Content.Headers.ContentType = new("application/json");
        return response;
    }

    /// <summary>Stands for the network.</summary>
    /// <param name="answer">Answers a request.</param>
    private sealed class Network(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public bool Disposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    /// <summary>A body as it comes from a connection: read once, of unknown length.</summary>
    /// <param name="text">The body.</param>
    private sealed class Body(string text) : MemoryStream(Encoding.UTF8.GetBytes(text))
    {
        /// <summary>What happens where the end would be.</summary>
        public Func<CancellationToken, Task> Then { get; set; } = _ => Task.CompletedTask;

        public bool AtEnd { get; private set; }

        public int Reads { get; private set; }

        /// <summary>The array of the last read.</summary>
        public byte[]? Array { get; private set; }

        public bool Disposed { get; private set; }

        public override bool CanSeek => false;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reads++;
            Array = MemoryMarshal.TryGetArray<byte>(buffer, out var part) ? part.Array : null;
            var read = await base.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                await Then(cancellationToken);
                AtEnd = true;
            }

            return read;
        }

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await base.CopyToAsync(destination, bufferSize, cancellationToken);
            await Then(cancellationToken);
            AtEnd = true;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
