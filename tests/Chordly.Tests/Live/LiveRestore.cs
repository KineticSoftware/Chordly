using System.Globalization;
using System.Net;
using System.Text;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>Something on the test server that is not as it should be.</summary>
/// <param name="What">What it is, in words that name nothing of the server's.</param>
/// <param name="Apply">Puts it right, or null when the restore cannot.</param>
internal sealed record LiveFix(string What, Func<Task>? Apply = null);

/// <summary>One part of the restore, looked at on its own so that a refusal does not stop the others.</summary>
/// <param name="Name">What the part is about.</param>
/// <param name="LookAsync">Reads the server and says what is wrong; nothing when all is right.</param>
internal sealed record LivePart(string Name, Func<Task<IReadOnlyList<LiveFix>>> LookAsync);

/// <summary>What a restore did.</summary>
/// <param name="Changed">What was put back.</param>
/// <param name="Left">What is still not as it should be.</param>
/// <param name="Warnings">What a person should know and the restore cannot help.</param>
/// <param name="Unset">The variables, without their prefix, whose settings were left alone because no value is given.</param>
internal sealed record LiveRestored(IReadOnlyList<string> Changed, IReadOnlyList<string> Left, IReadOnlyList<string> Warnings, IReadOnlyList<string> Unset)
{
    /// <summary>The result as lines for a log. A line that starts with <c>::warning::</c> or <c>::error::</c> is marked by GitHub.</summary>
    /// <returns>The lines.</returns>
    public string Report()
    {
        var text = new StringBuilder();
        foreach (var warning in Warnings)
        {
            text.Append("::warning::").Append(warning).Append('\n');
        }

        foreach (var changed in Changed)
        {
            text.Append("Put back: ").Append(changed).Append('\n');
        }

        foreach (var left in Left)
        {
            text.Append("::error::Not put back: ").Append(left).Append('\n');
        }

        if (Unset.Count > 0)
        {
            text.Append("Left alone, as no value is set for ").Append(LiveRestoreValues.Prefix).Append("...: ").AppendJoin(", ", Unset).Append('\n');
        }

        if (Changed.Count == 0 && Left.Count == 0)
        {
            text.Append("Nothing had to be put back.\n");
        }

        return text.ToString();
    }
}

/// <summary>One of the test bots, as the restore uses it.</summary>
/// <param name="Number">Its number.</param>
/// <param name="Discord">Sends its requests.</param>
/// <param name="Id">Its user ID, once Discord has given it.</param>
/// <param name="Who">What it is called in the report. With several bots its number is in it, so that what one was refused does not stand for another.</param>
internal sealed record LiveRestoreAccount(int Number, LiveRestoreDiscord Discord, ulong Id = 0, string Who = "the bot");

/// <summary>
/// Puts the test server back after a live run, whatever became of the run: it needs no memory of it, sends nothing where all is
/// right, and reads again after a change. Before the first change it makes sure that each bot is in the test server and no other.
/// A run can have used any of the bots, so what belongs to a bot is put back for each of them. What belongs to the server is put
/// back once, by the first. No role is made for any of it, as Discord counts those.
/// </summary>
/// <param name="pool">The test bots.</param>
/// <param name="guild">ID of the test server.</param>
/// <param name="values">How the server should be set up.</param>
/// <param name="member">User ID of the member bot, or null.</param>
/// <param name="banTarget">User ID of the ban target, or null.</param>
internal sealed class LiveRestore(IReadOnlyList<LiveRestoreAccount> pool, ulong guild, LiveRestoreValues values, ulong? member, ulong? banTarget)
{
    /// <summary>How many times what is wrong is changed before it is given up on.</summary>
    public const int Rounds = 3;

    private readonly SortedSet<string> _warnings = new(StringComparer.Ordinal);

    /// <summary>The bots that could not be used, and why. They stay on the list of what is left, as nothing of theirs was looked at.</summary>
    private readonly List<string> _unused = [];

    /// <summary>Restores the server.</summary>
    /// <param name="pause">How long to wait before looking again after a change.</param>
    /// <returns>What was done and what is left.</returns>
    /// <exception cref="LiveRestoreException">No bot is in the test server alone; nothing was changed.</exception>
    public async Task<LiveRestored> RunAsync(TimeSpan pause)
    {
        var bots = await RequireTestServerAsync(pause);
        var first = bots[0].Discord;
        ulong[] ids = [.. bots.Select(bot => bot.Id)];
        // The settings come before the sweep, as Discord does not delete a channel a Community server relies on.
        List<LivePart> parts =
        [
            .. bots.SelectMany(bot => new LiveRestoreBots(bot, guild, values, _warnings).Parts()),
            .. new LiveRestoreOthers(first, guild, ids, _warnings).Parts(member, banTarget),
            .. new LiveRestoreServer(first, guild, ids, values, _warnings).Parts(),
            .. new LiveRestoreSweep(bots, guild).Parts(),
        ];
        SortedSet<string> changed = new(StringComparer.Ordinal);
        Dictionary<string, string> refused = new(StringComparer.Ordinal);
        for (var round = 0; ; round++)
        {
            var found = await LookAsync(parts);

            // Done when nothing is wrong. After a try, also when nothing of what is wrong can be changed.
            if (found.Count == 0 || round == Rounds || (round > 0 && found.TrueForAll(fix => fix.Apply is null)))
            {
                return Result(changed, refused, found);
            }

            foreach (var fix in found)
            {
                if (fix.Apply is null)
                {
                    continue;
                }

                try
                {
                    await fix.Apply();
                    changed.Add(fix.What);
                }
                catch (Exception e)
                {
                    refused[fix.What] = LiveRestoreDiscord.Describe(e);
                }
            }

            await Task.Delay(pause, CancellationToken.None);
        }
    }

    /// <summary>Sorts out what was put back and what is left.</summary>
    /// <param name="changed">What a change was accepted for.</param>
    /// <param name="refused">Why a change was not accepted.</param>
    /// <param name="found">What is still wrong.</param>
    /// <returns>The result.</returns>
    private LiveRestored Result(SortedSet<string> changed, Dictionary<string, string> refused, List<LiveFix> found)
    {
        List<string> left = [.. _unused];
        foreach (var same in found.GroupBy(fix => fix.What, StringComparer.Ordinal))
        {
            changed.Remove(same.Key);
            var count = same.Count() > 1 ? string.Create(CultureInfo.InvariantCulture, $" (x{same.Count()})") : string.Empty;
            left.Add(same.Key + count + (refused.TryGetValue(same.Key, out var why) ? ": " + why : string.Empty));
        }

        return new([.. changed], left, [.. _warnings], values.Unset);
    }

    /// <summary>Looks at every part. One that cannot be read stands on the list of what is wrong, and is looked at again.</summary>
    /// <param name="parts">The parts.</param>
    /// <returns>Everything that is wrong.</returns>
    private static async Task<List<LiveFix>> LookAsync(IReadOnlyList<LivePart> parts)
    {
        List<LiveFix> found = [];
        foreach (var part in parts)
        {
            try
            {
                found.AddRange(await part.LookAsync());
            }
            catch (Exception e)
            {
                // It has something to "apply", nothing, so that there is another round and another look.
                found.Add(new($"{part.Name} could not be looked at ({LiveRestoreDiscord.Describe(e)})", () => Task.CompletedTask));
            }
        }

        return found;
    }

    /// <summary>
    /// Finds the bots that are in the test server and no other, and stops when there is none. The others still put the server back
    /// when one of several is not to be used, and nothing is done as that bot. One that is not set up as it must be is on the list
    /// of what is left, which fails the restore. One that Discord did not answer for is a warning. No server is named.
    /// </summary>
    /// <param name="pause">How long to wait before a read is made again.</param>
    /// <returns>The bots, with their IDs.</returns>
    private async Task<IReadOnlyList<LiveRestoreAccount>> RequireTestServerAsync(TimeSpan pause)
    {
        List<LiveRestoreAccount> bots = new(pool.Count);
        List<string> silent = [];
        foreach (var bot in pool)
        {
            try
            {
                var id = await IdentifyAsync(bot, pause);
                bots.Add(bot with { Id = id, Who = pool.Count == 1 ? "the bot" : string.Create(CultureInfo.InvariantCulture, $"test bot {bot.Number}") });
            }
            catch (LiveRestoreException e) when (pool.Count == 1)
            {
                throw new LiveRestoreException("Nothing was changed. " + e.Message);
            }
            catch (Exception e) when (pool.Count > 1)
            {
                var passing = IsPassing(e);
                (passing ? silent : _unused).Add(e is LiveRestoreException { NamesBot: true }
                    ? e.Message
                    : string.Create(CultureInfo.InvariantCulture, $"Test bot {bot.Number} was left alone{(passing ? ", as Discord did not answer for it" : string.Empty)}: {LiveRestoreDiscord.Describe(e)}"));
            }
        }

        if (bots.Count == 0)
        {
            throw new LiveRestoreException("Nothing was changed. No test bot can be used.\n" + string.Join('\n', _unused.Concat(silent)));
        }

        _warnings.UnionWith(silent);
        return bots;
    }

    /// <summary>Whether a request failed in a way that passes by itself: no answer, a limit, or an error of Discord's own.</summary>
    /// <param name="e">The failure.</param>
    /// <returns>False for a refusal, which stays until a person changes something.</returns>
    private static bool IsPassing(Exception e)
        => LiveStop.IsFailedRequest(e) && e is not RestException { StatusCode: < HttpStatusCode.InternalServerError and not HttpStatusCode.TooManyRequests };

    /// <summary>Makes sure that a bot is in the test server and no other.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="pause">How long to wait before a read is made again.</param>
    /// <returns>ID of the bot.</returns>
    /// <exception cref="LiveRestoreException">It is not, or Discord refuses it, and the message names it by its number; or Discord's answer cannot be read.</exception>
    private async Task<ulong> IdentifyAsync(LiveRestoreAccount bot, TimeSpan pause)
    {
        try
        {
            var servers = await ReadAsync(() => bot.Discord.ListAsync($"/users/@me/guilds"), pause);
            if (servers.Count != 1 || (string?)servers[0]["id"] != guild.ToString(CultureInfo.InvariantCulture))
            {
                throw new LiveRestoreException(LiveTestBot.Unusable(bot.Number, string.Create(
                    CultureInfo.InvariantCulture,
                    $"it must be in the server of CHORDLY_LIVE_GUILD_ID and no other. It is in {servers.Count} server(s), which is not that one alone.")), namesBot: true);
            }

            var me = await ReadAsync(() => bot.Discord.ObjectAsync($"/users/@me"), pause);
            return ulong.Parse((string)me["id"]!, CultureInfo.InvariantCulture);
        }
        catch (RestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new LiveRestoreException(LiveTestBot.Unusable(
                bot.Number, e.StatusCode == HttpStatusCode.Unauthorized ? "Discord refuses its token." : $"Discord does not let it do that ({LiveRestoreDiscord.Describe(e)})."), namesBot: true);
        }
    }

    /// <summary>
    /// Makes one of the reads everything else waits for, and makes it again when it fails, <see cref="Rounds"/> times in all. What
    /// it answers is not judged here: an answer that says the server is the wrong one is final.
    /// </summary>
    /// <param name="read">The read.</param>
    /// <param name="pause">How long to wait before it is made again.</param>
    /// <typeparam name="T">What is read.</typeparam>
    /// <returns>The answer.</returns>
    private static async Task<T> ReadAsync<T>(Func<Task<T>> read, TimeSpan pause)
    {
        for (var round = 1; ; round++)
        {
            try
            {
                return await read();
            }
            catch (Exception) when (round < Rounds)
            {
                await Task.Delay(pause, CancellationToken.None);
            }
        }
    }
}
