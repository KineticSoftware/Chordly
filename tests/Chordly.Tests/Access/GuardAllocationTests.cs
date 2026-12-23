using System.Net;
using System.Text.Json.Serialization.Metadata;
using System.Text.Json;
using Chordly.Access;
using Chordly.Configuration;
using Chordly.Tests.Support;
using NetCord.Rest;

namespace Chordly.Tests.Access;

/// <summary>
/// What the request handlers allocate for a request they let through (R-421): the guard, for one it has already placed, and preview
/// mode, for a read. Each case is measured with and without the handler, so that only its own share is left.
/// </summary>
public class GuardAllocationTests
{
    private const int Calls = 200;

    private static readonly JsonTypeInfo<JsonElement> BodyType = JsonMetadataServices.CreateValueInfo<JsonElement>(new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }, JsonMetadataServices.JsonElementConverter);

    [Theory]
    [InlineData("GET", "guilds/100/channels")]
    [InlineData("GET", "channels/5/messages?limit=50")]
    [InlineData("PATCH", "channels/5")]
    [InlineData("GET", "stage-instances/5")]
    [InlineData("GET", "webhooks/8/abc")]
    [InlineData("GET", "invites/abc?with_counts=true")]
    [InlineData("GET", "applications/1/entitlements/2")]
    [InlineData("GET", "applications/1/entitlements?guild_id=100&limit=100")]
    [InlineData("GET", "users/@me")]
    public void A_placed_request_costs_nothing_extra(string method, string path)
    {
        var extra = Extra(() => Request(method, path, body: null));

        Assert.True(extra == 0, $"{method} {path}: the guard allocates {extra} bytes a request.");
    }

    [Fact]
    public void A_read_costs_nothing_extra_in_preview_mode()
    {
        using var preview = new PreviewRequestHandler(new Transport());
        using var plain = new Transport();
        HttpRequestMessage Read() => Request("GET", "channels/5/messages?limit=50", body: null);

        var extra = (Allocated(preview, Read) - Allocated(plain, Read)) / Calls;

        Assert.True(extra == 0, $"Preview mode allocates {extra} bytes a read.");
    }

    [Theory]
    [InlineData("channels/5/messages", """{"content":"#","message_reference":{"message_id":"1","channel_id":"5"}}""")]
    [InlineData("channels/5/followers", """{"webhook_channel_id":"5","note":"#"}""")]
    [InlineData("users/@me/channels", """{"note":"#","recipient_id":"300"}""")]
    [InlineData("stage-instances", """{"topic":"#","channel_id":"5"}""")]
    [InlineData("applications/1/entitlements", """{"sku_id":"#","owner_id":"100","owner_type":1}""")]
    public void Reading_a_body_costs_nothing_that_grows_with_it(string path, string template)
    {
        long For(int length)
        {
            var body = JsonElement.Parse(template.Replace("#", new string('x', length), StringComparison.Ordinal));
            return Extra(() => Request("POST", path, body));
        }

        var (small, large) = (For(10), For(4000));

        // Writing the body out to look at it costs a little, whatever its length. A copy of the body would show as growth.
        Assert.True(large == small && small <= 1024, $"POST {path}: the guard allocates {small} bytes for a short body and {large} for a long one.");
    }

    /// <summary>A request as the client builds it, with the client's own kind of JSON body.</summary>
    private static HttpRequestMessage Request(string method, string path, JsonElement? body)
        => new(HttpMethod.Parse(method), "https://discord.com/api/v10/" + path) { Content = body is { } json ? new JsonContent<JsonElement>(json, BodyType) : null };

    /// <summary>The bytes a request costs through the guard, beyond what it costs without it.</summary>
    private static long Extra(Func<HttpRequestMessage> make)
    {
        var policy = Policies.From(new ChordlyOptions { AllowedGuildIds = "100", DirectMessages = "300" });
        using var guard = GuardedRequestHandler.Wrap(new Transport(), policy);
        using var plain = new Transport();
        return (Allocated(guard, make) - Allocated(plain, make)) / Calls;
    }

    private static long Allocated(IRestRequestHandler handler, Func<HttpRequestMessage> make)
    {
        void Send()
        {
            using var request = make();
            using var response = handler.SendAsync(request, CancellationToken.None).GetAwaiter().GetResult();
        }

        for (var i = 0; i < 100; i++)
        {
            Send(); // warm-up: JIT, pools and what the guard remembers
        }

        var lowest = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Calls; i++)
            {
                Send();
            }

            lowest = Math.Min(lowest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return lowest;
    }

    /// <summary>Stands for the connection: it reads the address and the body, as sending would, and answers at once.</summary>
    private sealed class Transport : IRestRequestHandler
    {
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            _ = request.RequestUri!.PathAndQuery;
            request.Content?.CopyToAsync(Stream.Null, CancellationToken.None).GetAwaiter().GetResult();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"type":0,"guild_id":"100"}""") });
        }

        public void AddDefaultHeader(string name, IEnumerable<string> values)
        {
        }

        public void Dispose()
        {
        }
    }
}
