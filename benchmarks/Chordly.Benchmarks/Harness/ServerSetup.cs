using System.Globalization;
using Chordly.Configuration;
using Chordly.Hosting;
using Chordly.Hosting.Logging;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// What both transports register: the server's own services, tools, filters and console logging, with <see cref="CannedDiscord"/>
/// in place of the client that would reach Discord. The gateway connection for the bot's status is left out; it works on a timer,
/// not per call.
/// </summary>
internal static class ServerSetup
{
    public static IMcpServerBuilder Add(IServiceCollection services, ILoggingBuilder logging, ConfigurationManager configuration)
    {
        // Settings from the environment would change what is measured without showing in the figures.
        if (configuration.GetSection(ChordlyOptions.SectionName).GetChildren().FirstOrDefault() is { } setting)
        {
            throw new InvalidOperationException($"The setting {setting.Path} is set outside the benchmarks. Remove it (as an environment variable: {setting.Path.Replace(":", "__", StringComparison.Ordinal)}).");
        }

        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{ChordlyOptions.SectionName}:{nameof(ChordlyOptions.Token)}"] = Fixtures.Token,
            [$"{ChordlyOptions.SectionName}:{nameof(ChordlyOptions.DefaultGuildId)}"] = Fixtures.GuildId.ToString(CultureInfo.InvariantCulture),
        });

        // The tool-call log is on by default, so its cost is part of every call. Its lines are thrown away.
        Console.SetError(TextWriter.Null);
        configuration.AddDiscordLogDefaults();
        logging.AddDiscordConsole(toStandardError: true);

        services.AddChordlyCore();

        // After the real client, so this one is used.
        services.AddSingleton(CannedDiscord.CreateClient());
        return services.AddChordlyMcpServer(configuration);
    }
}
