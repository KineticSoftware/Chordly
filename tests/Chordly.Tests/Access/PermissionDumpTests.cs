using Chordly.Access;
using Chordly.Tests.Support;

namespace Chordly.Tests.Access;

/// <summary>The permission dump command.</summary>
public class PermissionDumpTests
{
    [Fact]
    public void The_permission_dump_lists_every_tool_as_json_and_the_flag_is_recognised()
    {
        using StringWriter writer = new();

        Assert.Equal(0, PermissionDump.Run(writer));
        using var json = System.Text.Json.JsonDocument.Parse(writer.ToString());
        Assert.Equal(ExpectedTools.Count, json.RootElement.GetArrayLength());
        Assert.True(json.RootElement[0].TryGetProperty("required", out _));
        Assert.True(PermissionDump.IsRequested(["--transport", PermissionDump.Flag]));
        Assert.False(PermissionDump.IsRequested(["--transport", "http"]));
    }
}
