using System.Text.Json.Nodes;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// What the live test does to the test bot it uses: its limited intents, and its profile and <c>/botname</c> command. It is looked at for
/// every test bot, as nothing says which of them a stopped run used.
/// </summary>
/// <param name="bot">The test bot. Its own profile, intents and commands can only be changed as the bot itself.</param>
/// <param name="guild">ID of the server.</param>
/// <param name="who">What it is called in the report, such as "the bot" or "test bot 2".</param>
/// <param name="values">How the server should be set up.</param>
/// <param name="warnings">Where warnings go.</param>
internal sealed class LiveRestoreBots(LiveRestoreAccount bot, ulong guild, string who, LiveRestoreValues values, ISet<string> warnings)
{
    private readonly LiveRestoreMute _mute = new(bot.Discord, guild, bot.Id, who, warnings);

    private const ApplicationFlags Presence = ApplicationFlags.GatewayPresenceLimited;

    /// <summary>The intents the live test needs on.</summary>
    private const ApplicationFlags Needed = ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.GatewayMessageContentLimited;

    /// <summary>The command the live test registers for a moment.</summary>
    private const string TestCommand = "botname";

    /// <summary>The bot's intents, profile and commands.</summary>
    /// <returns>The parts.</returns>
    public IEnumerable<LivePart> Parts()
    {
        yield return new(who + "'s intents", IntentsAsync);
        yield return new(who + "'s profile", ProfileAsync);
        yield return new(who + "'s commands", CommandsAsync);
    }

    /// <summary>Server Members and Message Content on, Presence off. Discord takes no other flag in an edit and keeps the rest.</summary>
    /// <returns>The change, when one of them is not so.</returns>
    private async Task<IReadOnlyList<LiveFix>> IntentsAsync()
    {
        var flags = (ApplicationFlags)((int?)(await bot.Discord.ObjectAsync($"/applications/@me"))["flags"] ?? 0);
        if ((flags & (Needed | Presence)) == Needed)
        {
            return [];
        }

        return [new(who + "'s Server Members, Message Content or Presence intent", () => bot.Discord.SendAsync(
            HttpMethod.Patch, $"/applications/@me", new JsonObject { ["flags"] = (int)Needed }))];
    }

    /// <summary>
    /// The nickname, and the server avatar, banner and bio, which the live test takes away when it is done, and the server mute and
    /// deafen it puts on the bot in voice. Discord does not show a bot's bio, so it is cleared along with a nickname or a picture
    /// that the test left. The nickname variable is about the first bot; the others only lose a nickname that the test gave them.
    /// </summary>
    /// <returns>The changes.</returns>
    private async Task<IReadOnlyList<LiveFix>> ProfileAsync()
    {
        var me = await bot.Discord.ObjectAsync($"/guilds/{guild}/members/{bot.Id}");
        var nickname = (string?)me["nick"];
        var testNamed = LiveRestoreSweep.IsTestName(nickname);
        var wanted = bot.Number == 1 && values.BotNickname is { } given ? given.Value : testNamed ? null : nickname;
        List<LiveFix> found = [];
        if (nickname != wanted)
        {
            found.Add(new(who + "'s nickname", () =>
            {
                JsonObject body = new() { ["nick"] = wanted };
                if (testNamed)
                {
                    body["bio"] = string.Empty;
                }

                return ChangeSelfAsync(body);
            }));
        }

        if (me["avatar"] is not null || me["banner"] is not null)
        {
            found.Add(new(who + "'s server avatar or banner", () => ChangeSelfAsync(new() { ["avatar"] = null, ["banner"] = null, ["bio"] = string.Empty })));
        }

        _mute.Add(found, me);
        return found;
    }

    /// <summary>Changes the bot's own profile in the server.</summary>
    /// <param name="body">What to change.</param>
    /// <returns>Discord's answer.</returns>
    private Task<JsonNode?> ChangeSelfAsync(JsonObject body) => bot.Discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}/members/@me", body);

    /// <summary>The <c>/botname</c> command, which the live test registers and takes back.</summary>
    /// <returns>A deletion when it is there.</returns>
    private async Task<IReadOnlyList<LiveFix>> CommandsAsync()
    {
        var application = (string?)(await bot.Discord.ObjectAsync($"/applications/@me"))["id"];
        return
        [
            .. (await bot.Discord.ListAsync($"/applications/{application}/commands"))
                .Where(command => (string?)command["name"] == TestCommand)
                .Select(command => (string)command["id"]!)
                .Select(id => new LiveFix("the /botname command the live test registered", () => bot.Discord.DeleteAsync($"/applications/{application}/commands/{id}"))),
        ];
    }
}
