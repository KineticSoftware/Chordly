using System.Globalization;
using Chordly.Configuration;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The restore of the test server (R-123), run as a test so that it needs nothing the live test does not. It is skipped unless
/// <c>CHORDLY_LIVE_RESTORE</c> is set; docs/LIVE-TEST-RESTORE.md says how to run it.
/// </summary>
public class LiveRestoreJob
{
    /// <summary>Runs the restore.</summary>
    /// <returns>A task that finishes when the server is as it should be.</returns>
    [Fact]
    public async Task Put_the_test_server_back()
    {
        Assert.SkipWhen(
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHORDLY_LIVE_RESTORE")),
            "Set CHORDLY_LIVE_RESTORE, CHORDLY_LIVE_GUILD_ID and the test bot's token to restore a test server.");

        using var http = new HttpClient();
        var result = await RunAsync(
            Environment.GetEnvironmentVariable, token => new RestClient(new BotToken(token)), http, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5));

        var report = result.Report();
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        if (Environment.GetEnvironmentVariable("CHORDLY_LIVE_RESTORE_REPORT") is { Length: > 0 } path)
        {
            await File.WriteAllTextAsync(path, report, CancellationToken.None);
        }

        Assert.True(result.Left.Count == 0, "The test server is not as it should be:\n" + string.Join('\n', result.Left));
    }

    /// <summary>
    /// Reads the settings, checks them, and restores the server. Nothing is asked of Discord when a setting is wrong or missing. A
    /// failure is reported without any ID, name or token.
    /// </summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="client">Makes the test bot's client from its token.</param>
    /// <param name="http">Fetches pictures from Discord's CDN.</param>
    /// <param name="patience">How long one request may take.</param>
    /// <param name="pause">How long to wait before looking again after a change.</param>
    /// <returns>What was done and what is left.</returns>
    /// <exception cref="LiveRestoreException">The restore could not run.</exception>
    internal static async Task<LiveRestored> RunAsync(
        Func<string, string?> environment, Func<string, RestClient> client, HttpClient http, TimeSpan patience, TimeSpan pause)
    {
        try
        {
            if (!ulong.TryParse(environment("CHORDLY_LIVE_GUILD_ID")?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var guild))
            {
                throw new LiveRestoreException("Nothing was changed. CHORDLY_LIVE_GUILD_ID is not set to a server's ID.");
            }

            var values = LiveRestoreValues.Read(environment);

            // As the live test starts its servers: with a token file, a token in the environment is another bot's and is left out.
            var fromFile = !string.IsNullOrWhiteSpace(environment("CHORDLY_DISCORD_TOKEN_FILE"));
            var token = SecretFiles.Read(
                "CHORDLY_DISCORD_TOKEN", name => fromFile && name == "CHORDLY_DISCORD_TOKEN" ? null : environment(name));
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new LiveRestoreException("Nothing was changed. The test bot's token is not set.");
            }

            var member = Optional(environment, "CHORDLY_LIVE_MEMBER_TOKEN", LiveRestoreBots.IdOf);
            var banTarget = Optional(
                environment,
                "CHORDLY_LIVE_BAN_USER_ID",
                text => ulong.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null);
            using var rest = client(token);
            return await new LiveRestore(new LiveRestoreDiscord(rest, http, patience), guild, values, member, banTarget).RunAsync(pause);
        }
        catch (Exception e) when (e is not LiveRestoreException)
        {
            throw new LiveRestoreException("The restore stopped: " + LiveRestoreDiscord.Describe(e));
        }
    }

    /// <summary>The ID of one of the other bots, from a variable that may be left out.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="variable">The variable.</param>
    /// <param name="read">Gets the ID from its text.</param>
    /// <returns>The ID, or null when the variable is not set.</returns>
    /// <exception cref="LiveRestoreException">The variable is set to something else.</exception>
    private static ulong? Optional(Func<string, string?> environment, string variable, Func<string, ulong?> read)
        => environment(variable) is not { } text || string.IsNullOrWhiteSpace(text) ? null
            : read(text) ?? throw new LiveRestoreException($"Nothing was changed. {variable} is set, but not to what it should be.");
}
