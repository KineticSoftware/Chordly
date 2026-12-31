using System.Globalization;

namespace Chordly.Tests.Live;

/// <summary>
/// One of the test bots a run can use. It is named by its number alone, wherever that is said: its text holds no token, so that
/// printing it by mistake gives nothing away.
/// </summary>
/// <param name="number">Its number, from 1 to <see cref="LiveBotPool.Size"/>.</param>
/// <param name="token">Its token.</param>
/// <param name="tokenFile">The file the token was read from, or null when it was in the environment itself.</param>
internal sealed class LiveTestBot(int number, string token, string? tokenFile = null)
{
    /// <summary>Its number.</summary>
    public int Number => number;

    /// <summary>Its token. It must not be printed.</summary>
    public string Token => token;

    /// <summary>The variable that holds a bot's token. The same name with _FILE at the end names a file instead.</summary>
    /// <param name="number">The bot's number.</param>
    /// <returns>The name. The first bot has the one the server itself reads.</returns>
    public static string Variable(int number)
        => number == 1 ? "CHORDLY_DISCORD_TOKEN" : string.Create(CultureInfo.InvariantCulture, $"CHORDLY_LIVE_BOT_TOKEN_{number}");

    /// <summary>The repository secret that holds a bot's token.</summary>
    /// <param name="number">The bot's number.</param>
    /// <returns>The name.</returns>
    public static string Secret(int number)
        => number == 1 ? "DISCORD_TEST_BOT_TOKEN" : string.Create(CultureInfo.InvariantCulture, $"DISCORD_TEST_BOT_TOKEN_{number}");

    /// <summary>What to say of a bot that is not set up as it must be. It names the bot by its number, and where its token comes from.</summary>
    /// <param name="number">The bot's number.</param>
    /// <param name="problem">What is wrong with it, as a sentence that starts in the middle.</param>
    /// <returns>The text.</returns>
    public static string Unusable(int number, string problem)
        => string.Create(CultureInfo.InvariantCulture, $"Test bot {number} cannot be used: {problem} Check the secret {Secret(number)} (the variable {Variable(number)}) and the bot it belongs to.");

    /// <summary>A client for this bot (see <see cref="LiveBot.CreateClient"/>).</summary>
    /// <param name="limits">Sends the requests and remembers Discord's limits, or null when the caller does not ask about them.</param>
    /// <returns>The client; the caller disposes of it.</returns>
    public NetCord.Rest.RestClient CreateClient(LiveLimits? limits = null) => LiveBot.CreateClient(token, limits);

    /// <summary>
    /// Makes a server process run as this bot, whichever tokens the environment of the test holds: the server refuses to have both a
    /// token and a token file, and another bot's must not win.
    /// </summary>
    /// <param name="environment">What the process is started with, which is changed in place.</param>
    public void Give(Dictionary<string, string?> environment)
    {
        environment["CHORDLY_DISCORD_TOKEN"] = tokenFile is null ? token : null;
        environment["CHORDLY_DISCORD_TOKEN_FILE"] = tokenFile;
        environment["Discord__Token"] = null; // the same setting in the host's own form
    }

    /// <summary>Takes the tokens of the bots after the first away from a server process, which has no use for them.</summary>
    /// <param name="environment">What the process is started with, which is changed in place.</param>
    public static void TakeOthers(Dictionary<string, string?> environment)
    {
        for (var other = 2; other <= LiveBotPool.Size; other++)
        {
            var variable = Variable(other);
            environment[variable] = null;
            environment[variable + "_FILE"] = null;
        }
    }

    /// <summary>Takes every token of the live test away from a program that needs none, such as Docker.</summary>
    /// <returns>What the program is started with.</returns>
    public static Dictionary<string, string?> NoTokens()
    {
        Dictionary<string, string?> environment = new()
        {
            [Variable(1)] = null,
            [Variable(1) + "_FILE"] = null,
            ["Discord__Token"] = null,
            [LiveAccounts.MemberVariable] = null,
        };
        TakeOthers(environment);
        return environment;
    }

    /// <summary>What the bot is called in a log.</summary>
    /// <returns>Its number, and nothing else about it.</returns>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"test bot {number}");
}
