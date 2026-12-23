using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Configuration;

namespace Chordly.Invites;

/// <summary>
/// <c>--print-invite</c>: prints a bot authorize link with exactly the permissions the chosen tool groups need
/// (never Administrator), then exits. It makes no network call.
/// </summary>
internal static class InviteCommand
{
    public const string Flag = "--print-invite";

    /// <summary>What the command line asks of the link.</summary>
    /// <param name="ApplicationId">The application ID, or null to read it from the token.</param>
    /// <param name="GuildId">The server to invite the bot to, or null.</param>
    /// <param name="Groups">The tool groups as given, each possibly a comma-separated list; empty means all.</param>
    /// <param name="IncludeOptional">Whether to add the permissions only some tools use.</param>
    /// <param name="Commands">Whether to add the applications.commands scope.</param>
    internal sealed record Request(string? ApplicationId, string? GuildId, IReadOnlyList<string> Groups, bool IncludeOptional, bool Commands);

    /// <summary>Prints the link that adds the bot to a server with exactly the permissions of the chosen tool groups.</summary>
    /// <param name="request">What the command line asks of the link.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <param name="output">Where the link is written.</param>
    /// <param name="error">Where problems are written.</param>
    /// <returns>The process exit code: 0 on success, 2 for bad arguments.</returns>
    public static int Run(Request request, Func<string, string?> getEnvironmentVariable, TextWriter output, TextWriter error)
    {
        var (applicationId, guildId, _, includeOptional, commands) = request;
        List<string> groups = [];
        foreach (var list in request.Groups)
        {
            groups.AddRange(list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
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
