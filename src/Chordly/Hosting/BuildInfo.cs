namespace Chordly.Hosting;

/// <summary>The version and commit this build was made from, taken at compile time from <c>ThisAssembly</c>: nothing is read or built per call.</summary>
internal static class BuildInfo
{
    /// <summary>The command-line flag that prints the version and exits.</summary>
    private const string Flag = "--version";

    /// <summary>The version, for example <c>0.1.0</c> (the informational version without the commit that follows the plus sign).</summary>
    public static readonly string Version = VersionOf(ThisAssembly.Info.InformationalVersion);

    /// <summary>The short commit this build was made from.</summary>
    public const string Commit = ThisAssembly.Git.Sha;

    /// <summary>The line <c>--version</c> prints, for example <c>Chordly 0.1.0 (commit 9fe669d26)</c>.</summary>
    public static readonly string Text = $"Chordly {Version} (commit {Commit})";

    /// <summary>Whether the command line asks for the version instead of starting the server.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>True when the flag is present.</returns>
    public static bool IsRequested(string[] args) => args.Contains(Flag, StringComparer.Ordinal);

    /// <summary>The version number from an informational version such as <c>0.1.0+9fe669d268da</c>.</summary>
    /// <param name="informationalVersion">The informational version.</param>
    /// <returns>The text before the plus sign, or all of it when there is none.</returns>
    internal static string VersionOf(string informationalVersion)
    {
        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? informationalVersion : informationalVersion[..plus];
    }
}
