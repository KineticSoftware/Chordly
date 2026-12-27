using Chordly.Tests.Support;

namespace Chordly.Tests.Server;

/// <summary>Allocation budget for reading an audit log action name (R-071).</summary>
public class AuditLogReaderAllocationTests
{
    [Fact]
    public void Reading_an_audit_log_action_name_does_not_allocate()
    {
        Assert.Equal(NetCord.AuditLogEvent.AutoModerationBlockMessage, Chordly.Server.AuditLogReader.ParseAction("automoderation_block_message"));

        var bytes = AllocationMeter.PerHotCall(() => Chordly.Server.AuditLogReader.ParseAction("AutoModerationBlockMessage"));

        Assert.Equal(0, bytes);
    }
}
