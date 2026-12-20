using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Hosting.Settings;
using NetCord;

namespace Chordly.Invites;

/// <summary>
/// <c>--print-invite</c>: prints a bot authorize link with exactly the permissions the chosen tool groups need
/// (never Administrator), then exits. It makes no network call.
/// </summary>
internal static class InviteCommand
{
    public const string Flag = "--print-invite";

    /// <summary>Whether the command line asks for the invite link instead of starting the server.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>True when the flag is present.</returns>
    public static bool IsRequested(string[] args) => args.Contains(Flag, StringComparer.Ordinal);

    /// <summary>Prints the link that adds the bot to a server with exactly the permissions of the chosen tool groups.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <param name="output">Where the link is written.</param>
    /// <param name="error">Where problems are written.</param>
    /// <returns>The process exit code: 0 on success, 2 for bad arguments.</returns>
    public static int Run(string[] args, Func<string, string?> getEnvironmentVariable, TextWriter output, TextWriter error)
    {
        string? applicationId = null;
        string? guildId = null;
        List<string> groups = [];
        var includeOptional = false;
        var commands = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--application-id" when i + 1 < args.Length:
                    applicationId = args[++i];
                    break;
                case "--guild" when i + 1 < args.Length:
                    guildId = args[++i];
                    break;
                case "--groups" when i + 1 < args.Length:
                    groups.AddRange(args[++i].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
                    break;
                case "--include-optional":
                    includeOptional = true;
                    break;
                case "--commands":
                    commands = true;
                    break;
            }
        }

        if (applicationId is null && SecretFiles.Problem(getEnvironmentVariable) is { } secretProblem)
        {
            error.WriteLine($"ERROR: {secretProblem}");
            return 2;
        }

        applicationId ??= ApplicationIdFromToken(SecretFiles.Read("CHORDLY_DISCORD_TOKEN", getEnvironmentVariable));
        if (applicationId is null || !SnowflakeParser.TryParse(applicationId, out _))
        {
            error.WriteLine("ERROR: pass --application-id <id>, or set CHORDLY_DISCORD_TOKEN (or CHORDLY_DISCORD_TOKEN_FILE) so the application ID can be read from it.");
            return 2;
        }

        if (guildId is not null && !SnowflakeParser.TryParse(guildId, out _))
        {
            error.WriteLine("ERROR: --guild must be a Discord server ID (digits only).");
            return 2;
        }

        var known = PermissionCatalog.All.Select(t => t.Group).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (groups.FirstOrDefault(g => !known.Contains(g, StringComparer.OrdinalIgnoreCase)) is { } unknown)
        {
            error.WriteLine($"ERROR: unknown group '{unknown}'. Known groups: {string.Join(", ", known)}.");
            return 2;
        }

        var permissions = PermissionCatalog.Union(groups, includeOptional);
        var labels = PermissionCatalog.Labels(permissions);

        var sb = new StringBuilder();
        sb.AppendLine(PermissionCatalog.InviteUrl(applicationId, permissions, guildId, commands));
        sb.AppendLine();
        sb.AppendLine($"Scope: {(commands ? "bot and applications.commands (for /botname)" : "bot (no applications.commands)")}. Permissions ({PermissionCatalog.ToInteger(permissions)}): {(labels.Count == 0 ? "none" : string.Join(", ", labels))}.");
        sb.AppendLine($"Tool groups: {(groups.Count == 0 ? "all" : string.Join(", ", groups))}; optional permissions {(includeOptional ? "included" : "not included")}.");
        output.Write(sb.ToString());
        return 0;
    }

    /// <summary>A bot token starts with the base64 of the bot's user ID, which equals its application ID.</summary>
    /// <param name="token">The bot token.</param>
    /// <returns>The application ID, or null when the token has no readable first part.</returns>
    internal static string? ApplicationIdFromToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var first = token.Split('.')[0].Replace('-', '+').Replace('_', '/');
        first = first.PadRight(first.Length + ((4 - (first.Length % 4)) % 4), '=');
        try
        {
            var id = Encoding.UTF8.GetString(Convert.FromBase64String(first));
            return SnowflakeParser.TryParse(id, out _) ? id : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
