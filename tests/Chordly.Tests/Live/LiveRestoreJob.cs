using System.Globalization;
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
        var result = await RunAsync(Environment.GetEnvironmentVariable, token => new RestClient(new BotToken(token)), http, TimeSpan.FromSeconds(5));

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
    /// <param name="client">Makes a test bot's client from its token.</param>
    /// <param name="http">Fetches pictures from Discord's CDN.</param>
    /// <param name="pause">How long to wait before looking again after a change.</param>
    /// <returns>What was done and what is left.</returns>
    /// <exception cref="LiveRestoreException">The restore could not run.</exception>
    internal static async Task<LiveRestored> RunAsync(
        Func<string, string?> environment, Func<string, RestClient> client, HttpClient http, TimeSpan pause)
    {
        List<RestClient> clients = new(LiveBotPool.Size);
        try
        {
            if (!ulong.TryParse(environment("CHORDLY_LIVE_GUILD_ID")?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var guild))
            {
                throw new LiveRestoreException("Nothing was changed. CHORDLY_LIVE_GUILD_ID is not set to a server's ID.");
            }

            var values = LiveRestoreValues.Read(environment);
            var pool = Pool(environment);
            var member = Optional(environment, "CHORDLY_LIVE_MEMBER_TOKEN", token => LiveAccounts.IdOf(token.Trim()));
            var banTarget = Optional(environment, "CHORDLY_LIVE_BAN_USER_ID", text => text.Trim());
            foreach (var bot in pool)
            {
                clients.Add(client(bot.Token));
            }

            var bots = pool.Zip(clients, (bot, rest) => new LiveRestoreAccount(bot.Number, new LiveRestoreDiscord(rest, http, TimeSpan.FromSeconds(30)))).ToArray();
            return await new LiveRestore(bots, guild, values, member, banTarget).RunAsync(pause);
        }
        catch (Exception e) when (e is not LiveRestoreException)
        {
            throw new LiveRestoreException("The restore stopped: " + LiveRestoreDiscord.Describe(e));
        }
        finally
        {
            clients.ForEach(rest => rest.Dispose());
        }
    }

    /// <summary>The test bots that are set.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The bots, one or more.</returns>
    /// <exception cref="LiveRestoreException">There is none, or a variable gives no token or that of a bot named twice.</exception>
    private static List<LiveTestBot> Pool(Func<string, string?> environment)
    {
        try
        {
            return LiveBotPool.Read(environment) is { Count: > 0 } pool ? pool : throw new LiveRestoreException("Nothing was changed. The test bot's token is not set.");
        }
        catch (InvalidOperationException e)
        {
            throw new LiveRestoreException("Nothing was changed. " + e.Message); // it names variables and no value
        }
    }

    /// <summary>The ID of one of the other bots, from a variable that may be left out.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="variable">The variable.</param>
    /// <param name="read">Gets the ID, as text, from what it holds.</param>
    /// <returns>The ID, or null when the variable is not set.</returns>
    /// <exception cref="LiveRestoreException">The variable is set to something else.</exception>
    private static ulong? Optional(Func<string, string?> environment, string variable, Func<string, string?> read)
        => environment(variable) is not { } text || string.IsNullOrWhiteSpace(text) ? null
            : ulong.TryParse(read(text), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw new LiveRestoreException($"Nothing was changed. {variable} is set, but not to what it should be.");
}
