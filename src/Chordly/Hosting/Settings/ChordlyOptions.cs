using Chordly.Access;
using Chordly.Common;
using Chordly.Hosting.Http;
using Chordly.Presence;
using Microsoft.Extensions.Options;

namespace Chordly.Hosting.Settings;

/// <summary>
/// Settings bound from the <c>Discord</c> configuration section. The environment variables
/// <c>CHORDLY_DISCORD_TOKEN</c>, <c>CHORDLY_DISCORD_GUILD_ID</c> and the <c>CHORDLY_BOT_*</c> identity variables are mapped onto it
/// (see <see cref="ConfigurationExtensions"/>).
/// </summary>
public sealed class ChordlyOptions
{
    public const string SectionName = "Discord";

    /// <summary>Bot token. Never log this value.</summary>
    public string? Token { get; set; }

    /// <summary>The bot token, for the services that connect to the gateway; the server does not start without one.</summary>
    /// <returns>The token.</returns>
    /// <exception cref="InvalidOperationException">No token is set.</exception>
    public string RequireToken() => Token ?? throw new InvalidOperationException("The bot token is not set.");

    /// <summary>Optional default guild (server) ID, as a string snowflake.</summary>
    public string? DefaultGuildId { get; set; }

    /// <summary>How the bot presents itself in the default server.</summary>
    public BotIdentityOptions Identity { get; set; } = new();

    /// <summary>
    /// Longest time, in seconds, a single tool call may take before it is abandoned with a retryable error (0 turns the limit off).
    /// NetCord waits out Discord rate limits without a cap, so this is what keeps a persistent 429 from hanging the caller.
    /// </summary>
    public int ToolCallTimeoutSeconds { get; set; } = 120;

    /// <summary>Which tools are offered to the client.</summary>
    public ToolFilterOptions Tools { get; set; } = new();

    /// <summary>
    /// Ask the person to confirm a destructive tool (through MCP elicitation) before it runs. Off by default, because the normal
    /// protection is the client's own approval prompt. A client without elicitation is not asked.
    /// </summary>
    public bool ConfirmDestructive { get; set; }

    /// <summary>The servers the bot may act in, comma-separated; unset means any (R-115).</summary>
    public string? AllowedGuildIds { get; set; }

    /// <summary><c>true</c>, <c>false</c> or user IDs; unset means on, or off when <see cref="AllowedGuildIds"/> is set (R-116).</summary>
    public string? DirectMessages { get; set; }

    /// <summary>Where the server keeps its small state files (the per-server bot identities). Defaults to a <c>Chordly</c> folder in the user's local application data.</summary>
    public string? DataDirectory { get; set; }

    /// <summary>The optional <c>/botname</c> slash command.</summary>
    public CommandOptions Commands { get; set; } = new();

    /// <summary>Whether the bot shows as online in the member list (needs a gateway connection).</summary>
    public PresenceOptions Presence { get; set; } = new();

    /// <summary>A voice the agent is asked to use for the text it posts to Discord (sent in the server instructions).</summary>
    public PersonaOptions Persona { get; set; } = new();

    /// <summary>Access rules for the HTTP transport. Ignored on stdio, where the client is the process that started the server.</summary>
    public HttpAccessOptions Http { get; set; } = new();
}

/// <summary>
/// The slash command that lets members with Manage Server rename the bot. Off by default: it needs a gateway connection
/// (with no privileged intents) and only makes sense for a server that stays up, such as the HTTP mode or a container.
/// </summary>
public sealed class CommandOptions
{
    public bool Enabled { get; set; }

    /// <summary>At startup, put every stored nickname and bio back if Discord shows something else. Off by default.</summary>
    public bool EnforceIdentity { get; set; }
}

/// <summary>
/// Discord lists a bot as online only while it holds a gateway connection, and the tools use REST alone, so by default the bot
/// shows as offline. Turning this on opens a gateway connection with no intents (nothing privileged, no events) only to
/// carry the presence. On by default; <c>false</c> leaves the server REST-only (the bot then shows offline). With stdio the bot is
/// online only while a client has the server open.
/// </summary>
public sealed class PresenceOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary><c>online</c> (default), <c>idle</c> or <c>dnd</c>.</summary>
    public string Status { get; set; } = "online";

    /// <summary>
    /// Fixed custom status text under the bot's name (up to 128 characters). Left empty, the bot shows a small cute status that
    /// follows what it is doing: idle, reading, writing, or handling something destructive.
    /// </summary>
    public string? Activity { get; set; }

    /// <summary>
    /// Seconds a shown mood is kept before a different one replaces it, so the status does not flicker when an agent alternates
    /// reads and writes. A destructive call still changes it at once (after Discord's safe gap of five seconds). 0 turns the hold off.
    /// </summary>
    public int HoldSeconds { get; set; } = 30;

    internal const int MaxHoldSeconds = 3600;
}

/// <summary>
/// A writing voice for what the agent posts to Discord, delivered through the MCP server instructions that clients add to the agent's
/// context. The text lives in a file: the <c>persona.md</c> shipped next to the app, or the file named by <see cref="File"/>. It is a
/// request, not a guarantee: a client may ignore the instructions.
/// </summary>
public sealed class PersonaOptions
{
    /// <summary><c>false</c> turns the persona off even when a file is present. Unset or <c>true</c>: used when a text is found.</summary>
    public bool? Enabled { get; set; }

    /// <summary>Path of a text file holding the persona (up to <see cref="ServerPersona.MaxTextLength"/> characters), read once at start-up. Without it, the shipped <c>persona.md</c> is used; deleting that file means no persona.</summary>
    public string? File { get; set; }
}

/// <summary>Limits the tools a client can see and call, to keep a small model's context small or to make a deployment read-only.</summary>
public sealed class ToolFilterOptions
{
    /// <summary>Comma-separated tool groups to offer (for example <c>Messages,Channels</c>); empty offers every group.</summary>
    public string? Groups { get; set; }

    /// <summary>Offer only the tools that do not change anything.</summary>
    public bool ReadOnly { get; set; }
}

/// <summary>How the HTTP transport decides who may talk to it.</summary>
public sealed class HttpAccessOptions
{
    /// <summary>Shared secret; clients send <c>Authorization: Bearer &lt;token&gt;</c>. Required when the server listens beyond loopback. At least 16 characters.</summary>
    public string? Token { get; set; }

    /// <summary>Comma-separated browser origins allowed to call the server (a request with no Origin header, such as from an MCP client, is always fine).</summary>
    public string? AllowedOrigins { get; set; }

    /// <summary>
    /// Serve the read-only <c>/tools</c> page (tool names, descriptions and parameters) without a token. It holds no Discord data and
    /// calls nothing; the Host and Origin checks still apply. <c>false</c> removes the page.
    /// </summary>
    public bool ToolsPage { get; set; } = true;

    /// <summary>Comma-separated extra Host header values to accept (for example the name a reverse proxy forwards).</summary>
    public string? AllowedHosts { get; set; }
}

/// <summary>
/// Custom bot identity, applied to the default server when <see cref="ApplyOnStartup"/> is on. Off by default because it
/// is a write to Discord at startup. Images are read only from these configured paths, never from tool arguments.
/// </summary>
public sealed class BotIdentityOptions
{
    public bool ApplyOnStartup { get; set; }

    /// <summary>Display name in the default server (max 32 characters).</summary>
    public string? Nickname { get; set; }

    /// <summary>Server profile bio (max 190 characters).</summary>
    public string? Bio { get; set; }

    /// <summary>Path to a PNG, JPEG or GIF used as the bot's avatar in the default server.</summary>
    public string? AvatarPath { get; set; }

    /// <summary>Path to a PNG, JPEG or GIF used as the bot's banner in the default server.</summary>
    public string? BannerPath { get; set; }
}

internal sealed class ChordlyOptionsValidator : IValidateOptions<ChordlyOptions>
{
    /// <summary>Checks the options at start-up and says exactly what to fix: the token, the default server, the HTTP settings, the persona and so on.</summary>
    /// <param name="name">The name of the options instance.</param>
    /// <param name="options">The options to check.</param>
    /// <returns>Success, or a failure listing every problem.</returns>
    public ValidateOptionsResult Validate(string? name, ChordlyOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Token))
        {
            return ValidateOptionsResult.Fail(
                "CHORDLY_DISCORD_TOKEN is not set. Set the CHORDLY_DISCORD_TOKEN environment variable (or CHORDLY_DISCORD_TOKEN_FILE, or Discord:Token) to your bot token.");
        }

        if (!string.IsNullOrWhiteSpace(options.DefaultGuildId) && !SnowflakeParser.TryParse(options.DefaultGuildId, out _))
        {
            return ValidateOptionsResult.Fail(
                "CHORDLY_DISCORD_GUILD_ID must be a Discord server ID (digits only).");
        }

        if (!AccessPolicy.TryCreate(options, out _, out var accessProblem))
        {
            return ValidateOptionsResult.Fail(accessProblem!);
        }

        if (options.ToolCallTimeoutSeconds is < 0 or > 3600)
        {
            return ValidateOptionsResult.Fail("Discord:ToolCallTimeoutSeconds must be between 0 (no limit) and 3600.");
        }

        if (options.Http.Token is { } httpToken && httpToken.Length < HttpGuard.MinimumTokenLength)
        {
            return ValidateOptionsResult.Fail($"CHORDLY_HTTP_TOKEN must be at least {HttpGuard.MinimumTokenLength} characters.");
        }

        if (ToolFilter.UnknownGroup(options.Tools.Groups) is { } unknownGroup)
        {
            return ValidateOptionsResult.Fail($"CHORDLY_TOOL_GROUPS has an unknown group '{unknownGroup}'. Known groups: {string.Join(", ", ToolFilter.KnownGroups)}.");
        }

        if (options.Presence.HoldSeconds is < 0 or > PresenceOptions.MaxHoldSeconds)
        {
            return ValidateOptionsResult.Fail($"CHORDLY_PRESENCE_HOLD_SECONDS must be between 0 and {PresenceOptions.MaxHoldSeconds}.");
        }

        if (options.Presence.Enabled && !PresenceService.TryBuild(options.Presence, out _, out var presenceProblem))
        {
            return ValidateOptionsResult.Fail(presenceProblem);
        }

        if (ServerPersona.Problem(options.Persona) is { } personaProblem)
        {
            return ValidateOptionsResult.Fail(personaProblem);
        }

        var identity = options.Identity;
        if (identity.ApplyOnStartup && string.IsNullOrWhiteSpace(options.DefaultGuildId))
        {
            return ValidateOptionsResult.Fail(
                "CHORDLY_BOT_APPLY_IDENTITY needs CHORDLY_DISCORD_GUILD_ID: the identity is applied to the default server.");
        }

        if (identity.Nickname is { Length: > 32 })
        {
            return ValidateOptionsResult.Fail("CHORDLY_BOT_NICKNAME can be at most 32 characters.");
        }

        if (identity.Bio is { Length: > 190 })
        {
            return ValidateOptionsResult.Fail("CHORDLY_BOT_BIO can be at most 190 characters.");
        }

        return ValidateOptionsResult.Success;
    }
}
