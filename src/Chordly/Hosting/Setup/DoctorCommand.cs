using Chordly.Access;
using Chordly.Configuration;
using Chordly.Hosting.Http;
using Chordly.Hosting.Logging;
using Chordly.Hosting.Settings;
using Microsoft.Extensions.Options;
using NetCord.Rest;

namespace Chordly.Hosting.Setup;

/// <summary>
/// <c>--doctor</c>: builds the same services the server would, checks the settings and then the setup (see <see cref="Doctor"/>),
/// and exits. It changes nothing.
/// </summary>
internal static class DoctorCommand
{
    public const string Flag = "--doctor";

    /// <summary>Whether the command line asks for a check of the setup instead of starting the server.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>True when the flag is present.</returns>
    public static bool IsRequested(string[] args) => args.Any(IsFlag);

    /// <summary>Whether an argument is this command, written with or without a value.</summary>
    /// <param name="arg">The argument.</param>
    /// <returns>True for <c>--doctor</c> and <c>--doctor=...</c>.</returns>
    private static bool IsFlag(string arg) => arg == Flag || arg.StartsWith(Flag + "=", StringComparison.Ordinal);

    /// <summary>Checks the setup and writes what was found.</summary>
    /// <param name="args">The command-line arguments, for the host's own configuration syntax.</param>
    /// <param name="settings">Reads a setting by its variable name, from the command line or the environment.</param>
    /// <param name="output">Where the report is written.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="configure">Changes to the services, for tests.</param>
    /// <returns>The process exit code: 0 when nothing is wrong, 1 when something is.</returns>
    public static async Task<int> RunAsync(
        string[] args, Func<string, string?> settings, TextWriter output, CancellationToken cancellationToken, Action<IServiceCollection>? configure = null)
    {
        // Read here, not in Program, so a token file that cannot be used is a line of the report like any other problem.
        if (SecretFiles.Problem(settings) is { } secretProblem)
        {
            await output.WriteLineAsync($"  PROBLEM  Settings: {secretProblem}");
            return 1;
        }

        // The host would take the argument after a flag that has no value as its value, so the flag is left out.
        HostApplicationBuilder builder;
        try
        {
            builder = Host.CreateApplicationBuilder([.. CommandLineSettings.ForHost(args).Where(static a => !IsFlag(a))]);
        }
        catch (FormatException ex)
        {
            // An argument .NET cannot read, such as -x=1.
            await output.WriteLineAsync($"  PROBLEM  Settings: {ex.Message}");
            return 1;
        }

        builder.Configuration.AddDiscordEnvironmentAliases(settings).AddDiscordLogDefaults();
        if (SettingKinds.Problem(builder.Configuration) is { } kindProblem)
        {
            await output.WriteLineAsync($"  PROBLEM  Settings: {kindProblem}");
            return 1;
        }

        // The report is the only thing to read: what the libraries would log is left out.
        builder.Logging.ClearProviders();
        builder.Services.AddChordlyCore();
        configure?.Invoke(builder.Services);

        using var host = builder.Build();
        Doctor doctor;
        try
        {
            var launch = LaunchOptions.Parse(args, settings);

            // The settings first: a missing token or a bad value is reported as one, before anything is built from them.
            var services = host.Services;
            var options = services.GetRequiredService<IOptions<ChordlyOptions>>().Value;

            // The one thing the server checks when it starts over HTTP that the settings check does not.
            if (launch.Transport == TransportKind.Http && HttpGuard.StartupProblem(launch.HttpUrl, options.Http.Token) is { } problem)
            {
                await output.WriteLineAsync($"  PROBLEM  Settings: {problem}");
                return 1;
            }

            doctor = new Doctor(
                services.GetRequiredService<RestClient>(),
                options,
                services.GetRequiredService<AccessPolicy>(),
                services.GetRequiredService<ToolFilter>(),
                output);
        }
        catch (OptionsValidationException ex)
        {
            await output.WriteLineAsync($"  PROBLEM  Settings: {string.Join(' ', ex.Failures)}");
            return 1;
        }
        catch (InvalidOperationException ex)
        {
            // A setting of the Discord library's own that it cannot read, such as Discord:Version. SettingKinds covers Chordly's.
            await output.WriteLineAsync($"  PROBLEM  Settings: {ex.Message}");
            return 1;
        }
        catch (ArgumentException ex) when (ex.ParamName != "token")
        {
            await output.WriteLineAsync($"  PROBLEM  Settings: {ex.Message}");
            return 1;
        }
        catch (ArgumentException ex)
        {
            await output.WriteLineAsync($"  PROBLEM  Token: CHORDLY_DISCORD_TOKEN is not a valid bot token ({ex.Message}). Remove quotes and surrounding spaces.");
            return 1;
        }

        return await doctor.RunAsync(cancellationToken);
    }
}
