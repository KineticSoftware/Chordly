using Chordly.Images;
using Chordly.Tests.Support;

namespace Chordly.Tests.Images;

/// <summary>Allocation budget for the public address check (R-071).</summary>
public class RemoteImageAllocationTests
{
    [Fact]
    public void The_public_address_check_does_not_allocate()
    {
        var v4 = System.Net.IPAddress.Parse("8.8.8.8");
        var v6 = System.Net.IPAddress.Parse("2606:4700:4700::1111");
        Assert.Equal(0, AllocationMeter.PerHotCall(() => Assert.True(RemoteImage.IsPublic(v4) && RemoteImage.IsPublic(v6))));
    }
}
