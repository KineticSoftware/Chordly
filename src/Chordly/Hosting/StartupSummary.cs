using Chordly.Access;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Hosting.Http;
using Chordly.Hosting.Settings;
using Chordly.Presence;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using NetCord.Rest;

namespace Chordly.Hosting;

/// <summary>What the server was started with and which Discord servers it can see, written once so the console explains itself.</summary>
internal static partial class StartupSummary
{
    /// <summary>Writes the start-up summary: transport, tools offered, features, and the Discord servers the bot is in.</summary>
    /// <param name="services">The built service provider.</param>
    /// <param name="launch">How the server was started.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public static async Task LogAsync(IServiceProvider services, LaunchOptions launch, CancellationToken cancellationToken)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Chordly.Startup");
        var options = services.GetRequiredService<IOptions<ChordlyOptions>>().Value;
        var filter = services.GetRequiredService<ToolFilter>();

        var where = launch.Transport == TransportKind.Http
            ? $"http {launch.HttpUrl}/mcp ({(string.IsNullOrEmpty(options.Http.Token) ? "no token" : "bearer token required")})"
            : "stdio";
        Version(logger, BuildInfo.Version, BuildInfo.Commit);
        Transport(logger, where);
        if (ToolsPageUrl(launch, options) is { } toolsUrl)
        {
            ToolsPageAt(logger, toolsUrl);
        }

        var offered = services.GetServices<McpServerTool>().Count(tool => filter.Allows(tool.ProtocolTool.Name));
        var filterText = Describe(options.Tools);
        var timeout = options.ToolCallTimeoutSeconds > 0 ? $"{options.ToolCallTimeoutSeconds} s" : "no time";
        Tools(logger, offered, filterText, timeout);

        var presence = options.Presence.Enabled
            ? $"presence {options.Presence.Status}{(PresenceService.HasFixedText(options.Presence) ? string.Empty : " with a status that follows what the bot does")}"
            : "presence off (the bot shows offline)";
        Features(logger, presence, options.Commands.Enabled ? "on" : "off", ServerPersona.IsOn(options.Persona) ? "on" : "off");
        if (services.GetRequiredService<AccessPolicy>().Describe() is { } limits)
        {
            Limits(logger, limits);
        }

        if (options.Preview)
        {
            Previewing(logger);
        }

        try
        {
            var guilds = await services.GetRequiredService<RestClient>()
                .GetCurrentUserGuildsAsync(new GuildsPaginationProperties { BatchSize = 200 })
                .Take(200)
                .ToListAsync(cancellationToken);
            var names = string.Join(", ", guilds.Select(g => $"{g.Name} ({g.Id})"));
            Servers(logger, guilds.Count, names);

            if (SnowflakeParser.TryParse(options.DefaultGuildId, out var defaultGuild))
            {
                if (guilds.FirstOrDefault(g => g.Id == defaultGuild) is { } known)
                {
                    DefaultServer(logger, known.Name, new GuildId(defaultGuild));
                }
                else
                {
                    DefaultServerMissing(logger, new GuildId(defaultGuild));
                }
            }
            else if (guilds.Count != 1)
            {
                var hint = guilds.Count > 1 ? " (set CHORDLY_DISCORD_GUILD_ID to omit it)" : string.Empty;
                NoDefaultServer(logger, hint);
            }
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or OperationCanceledException)
        {
            ServersUnknown(logger, ex.Message);
        }

        Hint(logger);
    }

    [LoggerMessage(EventId = 10, Level = LogLevel.Information, Message = "Transport: {Where}")]
    private static partial void Transport(ILogger logger, string where);

    [LoggerMessage(EventId = 19, Level = LogLevel.Information, Message = "Tools page: {Url} (a read-only list of the tools; no token needed)")]
    private static partial void ToolsPageAt(ILogger logger, string url);

    [LoggerMessage(EventId = 11, Level = LogLevel.Information, Message = "Tools: {Offered} offered{Filter}; each call is limited to {Timeout}")]
    private static partial void Tools(ILogger logger, int offered, string filter, string timeout);

    [LoggerMessage(EventId = 12, Level = LogLevel.Information, Message = "Features: {Presence}, /botname {Commands}, persona {Persona}")]
    private static partial void Features(ILogger logger, string presence, string commands, string persona);

    [LoggerMessage(EventId = 13, Level = LogLevel.Information, Message = "The bot is in {Count} server(s): {Servers}")]
    private static partial void Servers(ILogger logger, int count, string servers);

    [LoggerMessage(EventId = 14, Level = LogLevel.Information, Message = "Default server: {Name} ({Guild})")]
    private static partial void DefaultServer(ILogger logger, string name, GuildId guild);

    [LoggerMessage(EventId = 15, Level = LogLevel.Warning, Message = "The default server {Guild} (CHORDLY_DISCORD_GUILD_ID) is not one the bot has joined; tools that omit guildId will fail until it is invited.")]
    private static partial void DefaultServerMissing(ILogger logger, GuildId guild);

    [LoggerMessage(EventId = 16, Level = LogLevel.Information, Message = "No default server: tools need a guildId{Hint}.")]
    private static partial void NoDefaultServer(ILogger logger, string hint);

    [LoggerMessage(EventId = 17, Level = LogLevel.Warning, Message = "Could not list the servers the bot is in: {Reason}")]
    private static partial void ServersUnknown(ILogger logger, string reason);

    [LoggerMessage(EventId = 18, Level = LogLevel.Information, Message = "One line is logged per tool call. More detail: Logging__LogLevel__NetCord=Debug (every Discord request). Less: Logging__LogLevel__Chordly.Tools=Warning.")]
    private static partial void Hint(ILogger logger);

    [LoggerMessage(EventId = 21, Level = LogLevel.Information, Message = "Limits: {Limits}")]
    private static partial void Limits(ILogger logger, string limits);

    [LoggerMessage(EventId = 22, Level = LogLevel.Warning, Message = "Preview mode (CHORDLY_PREVIEW) is on: nothing is changed; a tool reports what it would have sent.")]
    private static partial void Previewing(ILogger logger);

    [LoggerMessage(EventId = 20, Level = LogLevel.Information, Message = "Chordly {Version} (commit {Commit})")]
    private static partial void Version(ILogger logger, string version, string commit);

    /// <summary>
    /// Where to open the tools page, or null when it is not served (stdio, or switched off). A wildcard bind address such as the
    /// container's <c>0.0.0.0</c> is shown as loopback, because that is an address a browser can open.
    /// </summary>
    /// <param name="launch">How the server was started.</param>
    /// <param name="options">The server's options.</param>
    /// <returns>The page address, or null.</returns>
    internal static string? ToolsPageUrl(LaunchOptions launch, ChordlyOptions options)
        => launch.Transport == TransportKind.Http && options.Http.ToolsPage
            ? new Uri(HealthCheck.Target(launch.HttpUrl), ToolsPage.Path).ToString()
            : null;

    /// <summary>A short description of the tool filter for the start-up line, such as " (groups Messages, read-only)".</summary>
    /// <param name="filter">The filter settings.</param>
    /// <returns>The text, or empty text when nothing is filtered.</returns>
    private static string Describe(ToolFilterOptions filter)
    {
        List<string> parts = [];
        if (!string.IsNullOrWhiteSpace(filter.Groups))
        {
            parts.Add($"groups {filter.Groups}");
        }

        if (filter.ReadOnly)
        {
            parts.Add("read-only");
        }

        return parts.Count == 0 ? string.Empty : $" ({string.Join(", ", parts)})";
    }
}
