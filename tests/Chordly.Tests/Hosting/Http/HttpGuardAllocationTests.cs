using Chordly.Configuration;
using Chordly.Tests.Support;

namespace Chordly.Tests.Hosting.Http;

/// <summary>Allocation budget for the check on every HTTP request (R-071).</summary>
public class HttpGuardAllocationTests
{
    [Fact]
    public void Checking_an_http_request_against_the_guard_does_not_allocate()
    {
        var guard = new Chordly.Hosting.Http.HttpGuard("http://127.0.0.1:8085", new HttpAccessOptions { Token = "0123456789abcdef0123" });

        // Was 40 bytes per request: the host name without its port was a new string.
        var status = -1;
        Assert.Equal(0, AllocationMeter.PerHotCall(() => status = guard.Check("/mcp", "localhost:8085", null, "Bearer 0123456789abcdef0123")));
        Assert.Equal(0, status);
        Assert.Equal(403, guard.Check("/mcp", "evil.example:8085", null, "Bearer 0123456789abcdef0123"));
    }
}
