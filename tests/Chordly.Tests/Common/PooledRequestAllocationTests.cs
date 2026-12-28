using System.Net;
using System.Text;
using Chordly.Common;
using Chordly.Tests.Support;

namespace Chordly.Tests.Common;

/// <summary>What a request costs apart from the network (R-421): the same for a long answer as for a short one.</summary>
public class PooledRequestAllocationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_long_answer_allocates_no_more_than_a_short_one(bool lengthKnown)
    {
        var small = PerRequest(100, lengthKnown);
        var large = PerRequest(300_000, lengthKnown);

        // NetCord's own handler allocates 300,000 bytes more for the long one.
        Assert.InRange(large, 1, small + 100);
    }

    [Fact]
    public void The_reader_of_raw_json_takes_the_memory_over()
    {
        var json = $"\"{new string('a', 300_000)}\"";
        Assert.InRange(PerRequest(Encoding.UTF8.GetBytes(json), lengthKnown: false, asJson: true), 1, 2_100);
    }

    private static long PerRequest(int length, bool lengthKnown) => PerRequest(new byte[length], lengthKnown, asJson: false);

    /// <summary>The bytes one request allocates, with its answer read to the end.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="lengthKnown">Whether the answer says how long it is.</param>
    /// <param name="asJson">True to read it as raw JSON.</param>
    /// <returns>The bytes.</returns>
    private static long PerRequest(byte[] answer, bool lengthKnown, bool asJson)
    {
        using var handler = new PooledRequestHandler(new Network(answer, lengthKnown));
        var sink = new byte[answer.Length + 1];
        return AllocationMeter.PerHotCall(() =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/v10/users/@me");
            using var response = handler.SendAsync(request, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            using var body = response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            if (asJson)
            {
                using var json = PooledJson.ReadAsync(body, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
                Assert.NotNull(json);
            }
            else
            {
                Assert.Equal(answer.Length, body.ReadAtLeast(sink, sink.Length, throwOnEndOfStream: false));
            }
        });
    }

    /// <summary>Answers every request at once with the same bytes.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="lengthKnown">Whether to say how long it is.</param>
    private sealed class Network(byte[] answer, bool lengthKnown) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = lengthKnown ? new MemoryStream(answer) : new Unseekable(answer);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
        }
    }

    /// <summary>A stream that does not say how long it is.</summary>
    /// <param name="answer">The answer.</param>
    private sealed class Unseekable(byte[] answer) : MemoryStream(answer)
    {
        public override bool CanSeek => false;
    }
}
