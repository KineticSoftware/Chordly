using Chordly.Access;
using Chordly.Tests.Support;

namespace Chordly.Tests.Access;

/// <summary>Allocation budgets for reading and naming permissions (R-071).</summary>
public class PermissionAllocationTests
{
    [Fact]
    public void Parsing_permission_names_does_not_allocate()
    {
        var bytes = AllocationMeter.PerHotCall(() => Assert.NotNull(PermissionNames.ParseNames("VIEW_CHANNEL, MESSAGE_SEND , Manage Messages", "p")));
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void Naming_permissions_allocates_only_the_list_it_returns()
    {
        var some = NetCord.Permissions.ViewChannel | NetCord.Permissions.SendMessages | NetCord.Permissions.ManageMessages;
        Assert.Equal(3, PermissionCatalog.Labels(some).Count);

        var bytes = AllocationMeter.PerHotCall(() => PermissionCatalog.Labels(some));

        Assert.True(bytes <= 128, $"Labels allocated {bytes} bytes; the list and its array need about 100.");
    }
}
