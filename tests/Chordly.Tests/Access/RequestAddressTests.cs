using Chordly.Access;

namespace Chordly.Tests.Access;

/// <summary>The address of a request to Discord.</summary>
public class RequestAddressTests
{
    [Fact]
    public void The_address_of_a_request_is_returned()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/v10/users/@me");

        Assert.Same(request.RequestUri, request.Address());
    }

    [Fact]
    public void A_request_without_an_address_is_refused()
    {
        using var request = new HttpRequestMessage { RequestUri = null };

        Assert.Throws<InvalidOperationException>(() => request.Address());
    }
}
