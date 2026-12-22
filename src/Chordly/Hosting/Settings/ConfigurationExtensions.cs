namespace Chordly.Hosting.Settings;

internal static class ConfigurationExtensions
{
    /// <summary>
    /// Maps the <c>CHORDLY_DISCORD_TOKEN</c> and <c>CHORDLY_DISCORD_GUILD_ID</c> environment variables onto the
    /// <c>Discord:*</c> configuration keys. A token wrapped in matching quotes (a common env-file mistake) is unquoted.
    /// The two tokens may instead come from files (<c>CHORDLY_DISCORD_TOKEN_FILE</c>, <c>CHORDLY_HTTP_TOKEN_FILE</c>, see <see cref="SecretFiles"/>).
    /// </summary>
    /// <param name="configuration">The configuration builder.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable, or null for the real environment.</param>
    /// <param name="readFile">Reads a file's text, or null for the file system.</param>
    /// <returns>The same builder.</returns>
    public static IConfigurationBuilder AddDiscordEnvironmentAliases(
        this IConfigurationBuilder configuration,
        Func<string, string?>? getEnvironmentVariable = null,
        Func<string, string>? readFile = null)
    {
        getEnvironmentVariable ??= Environment.GetEnvironmentVariable;
        Dictionary<string, string?> values = [];

        // A secret file that cannot be read gives null here; Program reports it (SecretFiles.Problem) before the server starts.
        if (SecretFiles.Read("CHORDLY_DISCORD_TOKEN", getEnvironmentVariable, readFile) is { } token)
        {
            values["Discord:Token"] = token;
        }

        if (Clean(getEnvironmentVariable("CHORDLY_DISCORD_GUILD_ID")) is { } guildId)
        {
            values["Discord:DefaultGuildId"] = guildId;
        }

        Map(values, getEnvironmentVariable, "CHORDLY_BOT_NICKNAME", "Discord:Identity:Nickname");
        Map(values, getEnvironmentVariable, "CHORDLY_BOT_BIO", "Discord:Identity:Bio");
        Map(values, getEnvironmentVariable, "CHORDLY_BOT_AVATAR_PATH", "Discord:Identity:AvatarPath");
        Map(values, getEnvironmentVariable, "CHORDLY_BOT_BANNER_PATH", "Discord:Identity:BannerPath");
        Map(values, getEnvironmentVariable, "CHORDLY_BOT_APPLY_IDENTITY", "Discord:Identity:ApplyOnStartup");

        Map(values, getEnvironmentVariable, "CHORDLY_DATA_DIR", "Discord:DataDirectory");
        Map(values, getEnvironmentVariable, "CHORDLY_COMMANDS_ENABLED", "Discord:Commands:Enabled");
        Map(values, getEnvironmentVariable, "CHORDLY_COMMANDS_ENFORCE_IDENTITY", "Discord:Commands:EnforceIdentity");
        Map(values, getEnvironmentVariable, "CHORDLY_PRESENCE_ENABLED", "Discord:Presence:Enabled");
        Map(values, getEnvironmentVariable, "CHORDLY_PRESENCE_STATUS", "Discord:Presence:Status");
        Map(values, getEnvironmentVariable, "CHORDLY_PRESENCE_ACTIVITY", "Discord:Presence:Activity");
        Map(values, getEnvironmentVariable, "CHORDLY_PRESENCE_HOLD_SECONDS", "Discord:Presence:HoldSeconds");
        Map(values, getEnvironmentVariable, "CHORDLY_PERSONA_ENABLED", "Discord:Persona:Enabled");
        Map(values, getEnvironmentVariable, "CHORDLY_PERSONA_FILE", "Discord:Persona:File");
        Map(values, getEnvironmentVariable, "CHORDLY_TOOL_GROUPS", "Discord:Tools:Groups");
        Map(values, getEnvironmentVariable, "CHORDLY_READONLY", "Discord:Tools:ReadOnly");
        Map(values, getEnvironmentVariable, "CHORDLY_CONFIRM_DESTRUCTIVE", "Discord:ConfirmDestructive");
        Map(values, getEnvironmentVariable, "CHORDLY_ALLOWED_GUILD_IDS", "Discord:AllowedGuildIds");
        Map(values, getEnvironmentVariable, "CHORDLY_DIRECT_MESSAGES", "Discord:DirectMessages");
        if (SecretFiles.Read("CHORDLY_HTTP_TOKEN", getEnvironmentVariable, readFile) is { } httpToken)
        {
            values["Discord:Http:Token"] = httpToken;
        }

        Map(values, getEnvironmentVariable, "CHORDLY_HTTP_TOOLS_PAGE", "Discord:Http:ToolsPage");
        Map(values, getEnvironmentVariable, "CHORDLY_HTTP_ALLOWED_ORIGINS", "Discord:Http:AllowedOrigins");
        Map(values, getEnvironmentVariable, "CHORDLY_HTTP_ALLOWED_HOSTS", "Discord:Http:AllowedHosts");

        return values.Count == 0 ? configuration : configuration.AddInMemoryCollection(values);
    }

    /// <summary>Copies an environment variable into a configuration key when it has a value.</summary>
    /// <param name="values">The configuration values being built.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <param name="variable">The environment variable name.</param>
    /// <param name="key">The configuration key to set.</param>
    private static void Map(Dictionary<string, string?> values, Func<string, string?> getEnvironmentVariable, string variable, string key)
    {
        if (Clean(getEnvironmentVariable(variable)) is { } value)
        {
            values[key] = value;
        }
    }

    /// <summary>Trims a setting and treats empty text as not set.</summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The trimmed value, or null.</returns>
    internal static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == trimmed[^1] && trimmed[0] is '"' or '\'')
        {
            trimmed = trimmed[1..^1].Trim();
        }

        return trimmed.Length == 0 ? null : trimmed;
    }
}
