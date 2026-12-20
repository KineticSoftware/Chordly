using Chordly.Hosting.Settings;
using Chordly.Hosting;

namespace Chordly.Presence;

/// <summary>Builds the server instructions, adding the persona text when there is one.</summary>
internal static class ServerPersona
{
    internal const int MaxTextLength = 2000;

    /// <summary>The persona file shipped next to the app. Edit it in place, or delete it to run without a persona.</summary>
    internal const string BundledFileName = "persona.md";

    /// <summary>
    /// The persona text: the contents of <c>File</c> when one is configured, else the bundled <c>persona.md</c> next to the app, else null
    /// (no persona). Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when a file cannot be read.
    /// </summary>
    /// <param name="persona">The persona settings.</param>
    /// <param name="appDirectory">The folder of the bundled persona file, or null for the application folder.</param>
    /// <returns>The persona text, or null when it is switched off.</returns>
    internal static string? TextOf(PersonaOptions persona, string? appDirectory = null)
    {
        if (persona.Enabled == false)
        {
            return null;
        }

        var path = string.IsNullOrWhiteSpace(persona.File)
            ? Path.Combine(appDirectory ?? AppContext.BaseDirectory, BundledFileName)
            : persona.File.Trim();

        // A configured file must exist (a mistake should not pass quietly); the bundled one may be deleted.
        if (string.IsNullOrWhiteSpace(persona.File) && !File.Exists(path))
        {
            return null;
        }

        return File.ReadAllText(path).Trim() is { Length: > 0 } text ? text : null;
    }

    /// <summary>Whether a persona will be sent: not switched off, and a text is found. Unreadable files count as off (see <see cref="Problem"/>).</summary>
    /// <param name="persona">The persona settings, or null.</param>
    /// <param name="appDirectory">The folder of the bundled persona file, or null for the application folder.</param>
    /// <returns>True when there is persona text to use.</returns>
    internal static bool IsOn(PersonaOptions? persona, string? appDirectory = null)
        => persona is not null && Problem(persona, appDirectory) is null && TextOfOrNull(persona, appDirectory) is not null;

    /// <summary>What is wrong with the persona file, or null when it is fine, absent (bundled one deleted) or switched off.</summary>
    /// <param name="persona">The persona settings.</param>
    /// <param name="appDirectory">The folder of the bundled persona file, or null for the application folder.</param>
    /// <returns>The problem, or null.</returns>
    internal static string? Problem(PersonaOptions persona, string? appDirectory = null)
    {
        if (persona.Enabled == false)
        {
            return null;
        }

        string? text;
        try
        {
            text = TextOf(persona, appDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The persona file cannot be read: {ex.Message}";
        }

        return text switch
        {
            null when !string.IsNullOrWhiteSpace(persona.File) => $"The persona file '{persona.File.Trim()}' is empty. Write something in it, or set CHORDLY_PERSONA_ENABLED=false.",
            { Length: > MaxTextLength } => $"The persona text can be at most {MaxTextLength} characters.",
            _ => null,
        };
    }

    /// <summary>The instructions the server sends to clients: the base text and, when one is on, the persona.</summary>
    /// <param name="persona">The persona settings, or null.</param>
    /// <param name="appDirectory">The folder of the bundled persona file, or null for the application folder.</param>
    /// <returns>The instructions text.</returns>
    internal static string Instructions(PersonaOptions? persona, string? appDirectory = null)
    {
        // A file that cannot be used is reported by the options validator at start-up; the server never starts with it.
        if (persona is null || Problem(persona, appDirectory) is not null || TextOfOrNull(persona, appDirectory) is not { } text)
        {
            return ServiceCollectionExtensions.ServerInstructions;
        }

        return $"{ServiceCollectionExtensions.ServerInstructions} {text}";
    }

    /// <summary>The persona text, or null when the file cannot be read.</summary>
    /// <param name="persona">The persona settings.</param>
    /// <param name="appDirectory">The folder of the bundled persona file, or null.</param>
    /// <returns>The text, or null.</returns>
    private static string? TextOfOrNull(PersonaOptions persona, string? appDirectory)
    {
        try
        {
            return TextOf(persona, appDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
