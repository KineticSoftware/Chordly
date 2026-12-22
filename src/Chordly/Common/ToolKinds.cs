using ModelContextProtocol.Protocol;

namespace Chordly.Common;

/// <summary>What calling a tool can do, as its annotations say.</summary>
internal static class ToolKinds
{
    /// <summary>"read" changes nothing, "write" changes something, "DESTRUCTIVE" can destroy data (the same classes as docs/TOOLS.md).</summary>
    /// <param name="annotations">The tool's annotations, or null.</param>
    /// <returns><c>read</c>, <c>write</c> or <c>DESTRUCTIVE</c>.</returns>
    public static string Of(ToolAnnotations? annotations)
        => annotations?.ReadOnlyHint == true ? "read" : annotations?.DestructiveHint == true ? "DESTRUCTIVE" : "write";
}
