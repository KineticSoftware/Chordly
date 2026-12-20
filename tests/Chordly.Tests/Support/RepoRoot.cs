using System.Runtime.CompilerServices;

namespace Chordly.Tests.Support;

/// <summary>Finds the repository folder from this source file's own location, so it works wherever the build output goes.</summary>
internal static class RepoRoot
{
    public static string Path { get; } = Find();

    public static string File(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    private static string Find([CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(System.IO.Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
        {
            if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "Chordly.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Chordly.slnx not found above " + here);
    }
}
