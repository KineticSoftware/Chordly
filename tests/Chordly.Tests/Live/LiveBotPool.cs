using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Chordly.Common;
using Chordly.Configuration;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The test bots, of which a run uses one. Discord counts new roles for each bot on its own and gives one back every 11.5 minutes, so
/// with several bots a run need not wait for the bot of the run before it.
/// </summary>
internal static class LiveBotPool
{
    /// <summary>How many test bots there can be. The workflows name a secret for each.</summary>
    public const int Size = 4;

    /// <summary>Holds a number that says which bot is asked first (see <see cref="Start"/>).</summary>
    public const string StartVariable = "CHORDLY_LIVE_BOT_START";

    /// <summary>The bots whose tokens are set, in the order of their numbers. Any of them may be left out.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="readFile">Reads a file's text, or null for the file system.</param>
    /// <returns>The bots; none when no token is set.</returns>
    /// <exception cref="InvalidOperationException">A variable gives no token, or the token of a bot that another one gives. The message holds no value.</exception>
    public static List<LiveTestBot> Read(Func<string, string?> environment, Func<string, string>? readFile = null)
    {
        List<LiveTestBot> bots = new(Size);
        for (var number = 1; number <= Size; number++)
        {
            var variable = LiveTestBot.Variable(number);
            var file = environment(variable + "_FILE");
            var fromFile = !string.IsNullOrWhiteSpace(file);
            if (!fromFile && string.IsNullOrWhiteSpace(environment(variable)))
            {
                continue;
            }

            // With a token file, a token in the environment is another bot's and is left out.
            if (SecretFiles.Read(variable, name => fromFile && name == variable ? null : environment(name), readFile) is not { } token)
            {
                throw new InvalidOperationException($"{variable}{(fromFile ? "_FILE" : string.Empty)} (the secret {LiveTestBot.Secret(number)}) is set, but no token could be read from it.");
            }

            if (bots.Find(bot => IsSame(bot.Token, token)) is { } same)
            {
                throw new InvalidOperationException($"{variable} (the secret {LiveTestBot.Secret(number)}) is the token of the same bot as {LiveTestBot.Variable(same.Number)} (the secret {LiveTestBot.Secret(same.Number)}). Each must be another bot's.");
            }

            bots.Add(new LiveTestBot(number, token, fromFile ? file : null));
        }

        return bots;
    }

    /// <summary>
    /// Where in the circle of bots a run starts. The workflow gives the number of its run plus that of its attempt, so runs take the
    /// bots in turn, and one that is run again starts at the next bot.
    /// </summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="count">How many bots there are.</param>
    /// <returns>An index into the list of bots. Without a number, as on a developer's machine, it is the first.</returns>
    public static int Start(Func<string, string?> environment, int count)
        => count > 0 && ulong.TryParse(environment(StartVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var turn) ? (int)(turn % (ulong)count) : 0;

    /// <summary>
    /// Asks the bots in a circle until one can make and edit enough roles, and asks no further. When none can, the best of those asked
    /// is given: one that lacks only edits, whose steps the run then leaves out, or else one for which Discord did not answer. When
    /// every bot can make too few, the run is to end at once (see <see cref="LiveBotChoice.NoRun"/>).
    /// </summary>
    /// <param name="bots">The bots.</param>
    /// <param name="start">Index of the one to ask first.</param>
    /// <param name="guild">ID of the test server.</param>
    /// <param name="name">What to call the role each bot makes for it (see <see cref="LiveRoleLimits.AskAsync"/>).</param>
    /// <param name="limits">Makes what sends a bot's requests.</param>
    /// <returns>The choice.</returns>
    /// <exception cref="InvalidOperationException">There is no bot, or one is not set up as it must be, which is not passed over so that it is noticed.</exception>
    public static async Task<LiveBotChoice> ChooseAsync(IReadOnlyList<LiveTestBot> bots, int start, string guild, string name, Func<LiveTestBot, LiveLimits> limits)
    {
        List<LiveBotAnswer> answers = new(bots.Count);
        for (var i = 0; i < bots.Count; i++)
        {
            var answer = await AskAsync(bots[(start + i) % bots.Count], guild, name, limits);
            answers.Add(answer);
            if (answer.Rank == 0)
            {
                break;
            }
        }

        if (answers.Where(answer => answer.Rank is not null).MinBy(answer => answer.Rank) is not { } best)
        {
            throw new InvalidOperationException(answers.Count == 0
                ? $"The live test needs the test bot's token: {LiveTestBot.Variable(1)} is not set."
                : "The live test found no test bot it can use.\n" + string.Join('\n', answers.Select(answer => $"{answer.Bot}: {answer.Why}")));
        }

        return new LiveBotChoice(best, [.. answers.Where(answer => answer != best)], bots.Count);
    }

    /// <summary>
    /// Makes sure that a bot is in the test server and no other, and only then asks what it has left, which makes a role. A failure is
    /// told by its kind alone, as Discord's own words can name things.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="guild">ID of the test server.</param>
    /// <param name="name">What to call the role.</param>
    /// <param name="limits">Makes what sends the bot's requests.</param>
    /// <returns>What is known of the bot.</returns>
    /// <exception cref="InvalidOperationException">Its token is refused, it is in another server, or it may not make or edit roles. The message names it by its number.</exception>
    private static async Task<LiveBotAnswer> AskAsync(LiveTestBot bot, string guild, string name, Func<LiveTestBot, LiveLimits> limits)
    {
        if (LiveAccounts.IdOf(bot.Token) is null)
        {
            throw Broken(bot, "what is given for it is not a bot token.");
        }

        using var remembers = limits(bot);
        using var rest = bot.CreateClient(remembers);
        JsonArray? servers;
        try
        {
            servers = await RawRest.GetAsync(rest, $"/users/@me/guilds", LiveStop.Token) as JsonArray;
        }
        catch (RestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw Broken(bot, "Discord refuses its token.");
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            return new(bot, null, "it could not be asked which servers it is in: " + LiveRestoreDiscord.Describe(e));
        }

        if (servers is not [JsonObject only] || (string?)only["id"] != guild)
        {
            throw Broken(bot, $"it must be in the test server and no other. It is in {servers?.Count ?? 0} server(s), which is not that one alone.");
        }

        try
        {
            return new(bot, await LiveRoleLimits.AskAsync(rest, remembers, guild, name), null);
        }
        catch (RestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            // Waiting does not help here, so it is not passed over like a bot that got no answer.
            throw Broken(bot, e.StatusCode == HttpStatusCode.Forbidden ? $"it may not make or edit roles ({LiveRestoreDiscord.Describe(e)})." : "Discord refuses its token.");
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            return new(bot, new LiveRoleLimits(null, null), "Discord did not say how many roles it can make: " + LiveRestoreDiscord.Describe(e));
        }
    }

    /// <summary>What ends the run when a bot is not set up as it must be.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="problem">What is wrong with it.</param>
    /// <returns>The exception. It holds no token.</returns>
    private static InvalidOperationException Broken(LiveTestBot bot, string problem)
        => new(LiveTestBot.Unusable(bot.Number, problem));

    /// <summary>The user IDs of the bots that are set, which are in their tokens.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The IDs.</returns>
    public static string[] Ids(Func<string, string?> environment)
        => [.. Read(environment).Select(bot => LiveAccounts.IdOf(bot.Token)).OfType<string>()];

    /// <summary>Whether two tokens are one bot's. A bot's ID is in its token, and two tokens of a bot can differ.</summary>
    /// <param name="one">A token.</param>
    /// <param name="other">Another.</param>
    /// <returns>True when they are.</returns>
    private static bool IsSame(string one, string other)
        => one == other || (LiveAccounts.IdOf(one) is { } id && id == LiveAccounts.IdOf(other));
}
