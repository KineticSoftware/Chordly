namespace Chordly.Configuration;

/// <summary>
/// Secrets (the bot token and the HTTP bearer token) may come from a file instead of the environment: <c>CHORDLY_DISCORD_TOKEN_FILE</c> and
/// <c>CHORDLY_HTTP_TOKEN_FILE</c>. Docker and Kubernetes mount secrets as files (<c>/run/secrets/...</c>), which keeps them out of
/// <c>docker inspect</c> and out of the process environment. Set either the variable or its <c>_FILE</c> twin, not both.
/// A problem message names the variable and, unless it could be a token, the path. It never has the file's contents.
/// </summary>
internal static class SecretFiles
{
    internal const string Suffix = "_FILE";

    internal static readonly string[] Variables = ["CHORDLY_DISCORD_TOKEN", "CHORDLY_HTTP_TOKEN"];

    /// <summary>The secret from <paramref name="variable"/>, or from the file named by <c>variable_FILE</c>; null when neither gives one (see <see cref="Problem"/>).</summary>
    /// <param name="variable">The setting's environment variable name.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <param name="readFile">Reads a file's text, or null for the file system.</param>
    /// <returns>The value, or null when neither is set.</returns>
    internal static string? Read(string variable, Func<string, string?> getEnvironmentVariable, Func<string, string>? readFile = null)
        => Resolve(variable, getEnvironmentVariable, readFile).Value;

    /// <summary>What is wrong with the first secret file setting, or null when all are fine or unset.</summary>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <param name="readFile">Reads a file's text, or null for the file system.</param>
    /// <returns>The problem, or null.</returns>
    internal static string? Problem(Func<string, string?> getEnvironmentVariable, Func<string, string>? readFile = null)
    {
        foreach (var variable in Variables)
        {
            if (Resolve(variable, getEnvironmentVariable, readFile).Problem is { } problem)
            {
                return problem;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the path of a token file may be repeated. A token put where its file belongs is long, and is neither a whole
    /// path nor a file that is here. A bot token has no slashes, so one in the bot token's path marks it as a path too.
    /// </summary>
    /// <param name="variable">The secret's environment variable name.</param>
    /// <param name="path">The path as given.</param>
    /// <returns>True when it cannot be a token.</returns>
    internal static bool CanShow(string variable, string path)
        => path.Length < SettingText.ShortestSecret
            || Path.IsPathRooted(path)
            || (variable == "CHORDLY_DISCORD_TOKEN" && path.AsSpan().ContainsAny('/', '\\'))
            || File.Exists(path);

    /// <summary>The problem with a token file whose path is not repeated.</summary>
    /// <param name="variable">The secret's environment variable name.</param>
    /// <returns>The message.</returns>
    internal static string Hidden(string variable)
        => $"{variable}{Suffix} points to a file that cannot be read (the path is not shown, in case it is a token). To give the token itself, use {variable}.";

    /// <summary>Reads one setting from the variable or from its file, refusing both set at once, and an unreadable or empty file.</summary>
    /// <param name="variable">The setting's environment variable name.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <param name="readFile">Reads a file's text, or null for the file system.</param>
    /// <returns>The value and the problem; at most one of them is set.</returns>
    private static (string? Value, string? Problem) Resolve(string variable, Func<string, string?> getEnvironmentVariable, Func<string, string>? readFile)
    {
        var direct = SettingText.Clean(getEnvironmentVariable(variable));
        var fileVariable = variable + Suffix;
        if (SettingText.Clean(getEnvironmentVariable(fileVariable)) is not { } path)
        {
            return (direct, null);
        }

        if (direct is not null)
        {
            return (null, $"Set either {variable} or {fileVariable}, not both.");
        }

        string content;
        try
        {
            content = (readFile ?? File.ReadAllText)(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (null, CanShow(variable, path) ? $"{fileVariable} points to '{path}', which cannot be read: {ex.Message}" : Hidden(variable));
        }

        return SettingText.Clean(content) is { } secret
            ? (secret, null)
            : (null, $"{fileVariable} points to '{path}', which is empty.");
    }
}
