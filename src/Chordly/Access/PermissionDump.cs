using System.Text.Json;

namespace Chordly.Access;

/// <summary>
/// <c>--print-tool-permissions</c>: prints every tool with its group and declared permissions as JSON, then exits. The
/// per-tool matrix in docs/PERMISSIONS.md is generated from this, so the code stays the single source of truth.
/// </summary>
internal static class PermissionDump
{
    public const string Flag = "--print-tool-permissions";

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    /// <summary>Whether the command line asks for the permission table instead of starting the server.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>True when the flag is present.</returns>
    public static bool IsRequested(string[] args) => args.Contains(Flag, StringComparer.Ordinal);

    /// <summary>Writes every tool with the permissions it needs as JSON.</summary>
    /// <param name="output">Where the JSON is written.</param>
    /// <returns>The process exit code, always 0.</returns>
    public static int Run(TextWriter output)
    {
        var rows = PermissionCatalog.All.Select(t => new
        {
            tool = t.Tool,
            group = t.Group,
            readOnly = t.ReadOnly,
            required = PermissionCatalog.Labels(t.Required),
            optional = PermissionCatalog.Labels(t.Optional),
            note = t.When ?? string.Empty,
        });

        output.WriteLine(JsonSerializer.Serialize(rows, s_json));
        return 0;
    }
}
