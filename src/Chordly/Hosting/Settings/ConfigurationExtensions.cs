using System.Collections.Frozen;
using Chordly.Configuration;

namespace Chordly.Hosting.Settings;

internal static class ConfigurationExtensions
{
    /// <summary>The settings that are copied as they are onto a configuration key.</summary>
    private static readonly (string Variable, string Key)[] s_copied =
    [
        ("CHORDLY_DISCORD_GUILD_ID", "Discord:DefaultGuildId"),
        ("CHORDLY_BOT_NICKNAME", "Discord:Identity:Nickname"),
        ("CHORDLY_BOT_BIO", "Discord:Identity:Bio"),
        ("CHORDLY_BOT_AVATAR_PATH", "Discord:Identity:AvatarPath"),
        ("CHORDLY_BOT_BANNER_PATH", "Discord:Identity:BannerPath"),
        ("CHORDLY_BOT_APPLY_IDENTITY", "Discord:Identity:ApplyOnStartup"),
        ("CHORDLY_DATA_DIR", "Discord:DataDirectory"),
        ("CHORDLY_COMMANDS_ENABLED", "Discord:Commands:Enabled"),
        ("CHORDLY_COMMANDS_ENFORCE_IDENTITY", "Discord:Commands:EnforceIdentity"),
        ("CHORDLY_PRESENCE_ENABLED", "Discord:Presence:Enabled"),
        ("CHORDLY_PRESENCE_STATUS", "Discord:Presence:Status"),
        ("CHORDLY_PRESENCE_ACTIVITY", "Discord:Presence:Activity"),
        ("CHORDLY_PRESENCE_HOLD_SECONDS", "Discord:Presence:HoldSeconds"),
        ("CHORDLY_PERSONA_ENABLED", "Discord:Persona:Enabled"),
        ("CHORDLY_PERSONA_FILE", "Discord:Persona:File"),
        ("CHORDLY_TOOL_GROUPS", "Discord:Tools:Groups"),
        ("CHORDLY_READONLY", "Discord:Tools:ReadOnly"),
        ("CHORDLY_CONFIRM_DESTRUCTIVE", "Discord:ConfirmDestructive"),
        ("CHORDLY_PREVIEW", "Discord:Preview"),
        ("CHORDLY_ALLOWED_GUILD_IDS", "Discord:AllowedGuildIds"),
        ("CHORDLY_DIRECT_MESSAGES", "Discord:DirectMessages"),
        ("CHORDLY_HTTP_TOOLS_PAGE", "Discord:Http:ToolsPage"),
        ("CHORDLY_HTTP_ALLOWED_ORIGINS", "Discord:Http:AllowedOrigins"),
        ("CHORDLY_HTTP_ALLOWED_HOSTS", "Discord:Http:AllowedHosts"),
    ];

    /// <summary>
    /// The configuration key each variable stands for, so that a key on the command line can win over the variable. The listen
    /// address is .NET's <c>urls</c>.
    /// </summary>
    internal static readonly FrozenDictionary<string, string> Keys = new Dictionary<string, string>(s_copied.ToDictionary(), StringComparer.Ordinal)
    {
        ["CHORDLY_DISCORD_TOKEN"] = "Discord:Token",
        ["CHORDLY_DISCORD_TOKEN_FILE"] = "Discord:Token",
        ["CHORDLY_HTTP_TOKEN"] = "Discord:Http:Token",
        ["CHORDLY_HTTP_TOKEN_FILE"] = "Discord:Http:Token",
        ["CHORDLY_HTTP_URL"] = "urls",
    }.ToFrozenDictionary(StringComparer.Ordinal);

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

        foreach (var (variable, key) in s_copied)
        {
            Map(values, getEnvironmentVariable, variable, key);
        }

        if (SecretFiles.Read("CHORDLY_HTTP_TOKEN", getEnvironmentVariable, readFile) is { } httpToken)
        {
            values["Discord:Http:Token"] = httpToken;
        }

        return values.Count == 0 ? configuration : configuration.AddInMemoryCollection(values);
    }

    /// <summary>Copies an environment variable into a configuration key when it has a value.</summary>
    /// <param name="values">The configuration values being built.</param>
    /// <param name="getEnvironmentVariable">Reads an environment variable.</param>
    /// <param name="variable">The environment variable name.</param>
    /// <param name="key">The configuration key to set.</param>
    private static void Map(Dictionary<string, string?> values, Func<string, string?> getEnvironmentVariable, string variable, string key)
    {
        if (SettingText.Clean(getEnvironmentVariable(variable)) is { } value)
        {
            values[key] = value;
        }
    }
}
