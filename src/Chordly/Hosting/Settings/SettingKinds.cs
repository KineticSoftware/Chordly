namespace Chordly.Hosting.Settings;

/// <summary>
/// Checks that every setting which is a switch or a number can be read as one. The configuration binder throws on a value such as
/// <c>yes</c> for a switch, and parts of the configuration are read while the host is still being built, so this runs before that.
/// </summary>
internal static class SettingKinds
{
    /// <summary>
    /// The settings that are not text: the configuration key, the environment variable where there is one, and whether it is a number
    /// rather than a switch. A test keeps this list complete.
    /// </summary>
    internal static readonly (string Key, string? Variable, bool IsNumber)[] NotText =
    [
        ("Discord:ToolCallTimeoutSeconds", null, true),
        ("Discord:ConfirmDestructive", "CHORDLY_CONFIRM_DESTRUCTIVE", false),
        ("Discord:Preview", "CHORDLY_PREVIEW", false),
        ("Discord:Identity:ApplyOnStartup", "CHORDLY_BOT_APPLY_IDENTITY", false),
        ("Discord:Tools:ReadOnly", "CHORDLY_READONLY", false),
        ("Discord:Commands:Enabled", "CHORDLY_COMMANDS_ENABLED", false),
        ("Discord:Commands:EnforceIdentity", "CHORDLY_COMMANDS_ENFORCE_IDENTITY", false),
        ("Discord:Presence:Enabled", "CHORDLY_PRESENCE_ENABLED", false),
        ("Discord:Presence:HoldSeconds", "CHORDLY_PRESENCE_HOLD_SECONDS", true),
        ("Discord:Persona:Enabled", "CHORDLY_PERSONA_ENABLED", false),
        ("Discord:Http:ToolsPage", "CHORDLY_HTTP_TOOLS_PAGE", false),
    ];

    /// <summary>What is wrong with the first setting of the wrong kind. The value is not repeated, in case a secret was put there by mistake.</summary>
    /// <param name="configuration">The server's configuration.</param>
    /// <returns>The problem, naming the setting, or null when every one can be read.</returns>
    internal static string? Problem(IConfiguration configuration)
    {
        foreach (var (key, variable, isNumber) in NotText)
        {
            try
            {
                // The same calls the binder makes, so the two agree on what can be read (an empty value counts as unset).
                if (isNumber)
                {
                    _ = configuration.GetValue<int>(key);
                }
                else
                {
                    _ = configuration.GetValue<bool>(key);
                }
            }
            catch (InvalidOperationException)
            {
                var name = variable is null ? key : $"{variable} ({key})";
                return $"{name} must be {(isNumber ? "a whole number" : "true or false")}.";
            }
        }

        return null;
    }
}
