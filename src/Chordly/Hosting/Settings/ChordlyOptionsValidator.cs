using Chordly.Access;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Hosting.Http;
using Chordly.Presence;
using Microsoft.Extensions.Options;

namespace Chordly.Hosting.Settings;

/// <summary>Checks the settings at start-up, against the rules of each feature they belong to.</summary>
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
            return ValidateOptionsResult.Fail($"CHORDLY_TOOL_GROUPS has an unknown group {SettingText.Quoted(unknownGroup)}. Known groups: {string.Join(", ", ToolFilter.KnownGroups)}.");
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
