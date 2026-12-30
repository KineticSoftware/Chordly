using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// What the live test does to bots: the test bot's limited intents, its profile and <c>/botname</c> command in the server, the
/// member bot's state, and a ban of the ban target. No bot is ever kicked or banned here.
/// </summary>
/// <param name="discord">The test bot.</param>
/// <param name="guild">ID of the server.</param>
/// <param name="bot">ID of the test bot.</param>
/// <param name="values">How the server should be set up.</param>
/// <param name="warnings">Where warnings go.</param>
internal sealed class LiveRestoreBots(LiveRestoreDiscord discord, ulong guild, ulong bot, LiveRestoreValues values, ISet<string> warnings)
{
    private const ApplicationFlags Presence = ApplicationFlags.GatewayPresenceLimited;

    /// <summary>The intents the live test needs on.</summary>
    private const ApplicationFlags Needed = ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.GatewayMessageContentLimited;

    /// <summary>The command the live test registers for a moment.</summary>
    private const string TestCommand = "botname";

    /// <summary>Discord's code for a voice change to a member who is in no voice channel.</summary>
    private const int NotInVoice = 40032;

    private bool _cannotUnmute;

    /// <summary>The test bot's limited intents.</summary>
    /// <returns>The part.</returns>
    public IEnumerable<LivePart> IntentParts() => [new("the bot's intents", IntentsAsync)];

    /// <summary>The test bot's nickname, pictures and commands.</summary>
    /// <returns>The parts.</returns>
    public IEnumerable<LivePart> ProfileParts() => [new("the bot's profile", ProfileAsync), new("the bot's commands", CommandsAsync)];

    /// <summary>The member bot and the ban target, when they are named.</summary>
    /// <param name="member">User ID of the member bot, or null.</param>
    /// <param name="banTarget">User ID of the ban target, or null.</param>
    /// <returns>The parts.</returns>
    public IEnumerable<LivePart> OtherBotParts(ulong? member, ulong? banTarget)
    {
        if (member == bot || banTarget == bot || (banTarget is not null && banTarget == member))
        {
            warnings.Add("Two of the test bot, the member bot and the ban target are one account, so the other two were left alone.");
            yield break;
        }

        if (member is { } someone)
        {
            yield return new("the member bot", () => MemberAsync(someone));
        }

        if (banTarget is { } target)
        {
            yield return new("the ban target", () => BanAsync(target));
        }
    }

    /// <summary>The user ID in a bot token: its first part, in Base64.</summary>
    /// <param name="token">The token.</param>
    /// <returns>The ID, or null when this is not a bot token.</returns>
    internal static ulong? IdOf(string? token)
    {
        if (token?.Trim().Split('.') is not [var first, _, _] || !Base64Url.IsValid(first))
        {
            return null;
        }

        return ulong.TryParse(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(first)), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>Server Members and Message Content on, Presence off. Discord takes no other flag in an edit and keeps the rest.</summary>
    /// <returns>The change, when one of them is not so.</returns>
    private async Task<IReadOnlyList<LiveFix>> IntentsAsync()
    {
        var flags = (ApplicationFlags)((int?)(await discord.ObjectAsync($"/applications/@me"))["flags"] ?? 0);
        if ((flags & (Needed | Presence)) == Needed)
        {
            return [];
        }

        return [new("the bot's Server Members, Message Content or Presence intent", () => discord.SendAsync(
            HttpMethod.Patch, $"/applications/@me", new JsonObject { ["flags"] = (int)Needed }))];
    }

    /// <summary>
    /// The nickname, and the server avatar, banner and bio, which the live test takes away when it is done. Discord does not show a
    /// bot's bio, so it is cleared along with a nickname or a picture that the test left.
    /// </summary>
    /// <returns>The changes.</returns>
    private async Task<IReadOnlyList<LiveFix>> ProfileAsync()
    {
        var me = await discord.ObjectAsync($"/guilds/{guild}/members/{bot}");
        var nickname = (string?)me["nick"];
        var testNamed = LiveRestoreSweep.IsTestName(nickname);
        var wanted = values.BotNickname is { } given ? given.Value : testNamed ? null : nickname;
        List<LiveFix> found = [];
        if (nickname != wanted)
        {
            found.Add(new("the bot's nickname", () =>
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
            found.Add(new("the bot's server avatar or banner", () => ChangeSelfAsync(new() { ["avatar"] = null, ["banner"] = null, ["bio"] = string.Empty })));
        }

        return found;
    }

    /// <summary>Changes the test bot's own profile in the server.</summary>
    /// <param name="body">What to change.</param>
    /// <returns>Discord's answer.</returns>
    private Task<JsonNode?> ChangeSelfAsync(JsonObject body) => discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}/members/@me", body);

    /// <summary>The <c>/botname</c> command, which the live test registers and takes back.</summary>
    /// <returns>A deletion when it is there.</returns>
    private async Task<IReadOnlyList<LiveFix>> CommandsAsync()
    {
        var application = (string?)(await discord.ObjectAsync($"/applications/@me"))["id"];
        return
        [
            .. (await discord.ListAsync($"/applications/{application}/commands"))
                .Where(command => (string?)command["name"] == TestCommand)
                .Select(command => (string)command["id"]!)
                .Select(id => new LiveFix("the /botname command the live test registered", () => discord.DeleteAsync($"/applications/{application}/commands/{id}"))),
        ];
    }

    /// <summary>The member bot as it was added: no test nickname, no timeout, no verification bypass and none of the test's roles.</summary>
    /// <param name="member">ID of the member bot.</param>
    /// <returns>The changes.</returns>
    private async Task<IReadOnlyList<LiveFix>> MemberAsync(ulong member)
    {
        if (await discord.FindAsync($"/guilds/{guild}/members/{member}") is not { } now)
        {
            warnings.Add("The member bot is not in the server. A person has to add it.");
            return [];
        }

        List<LiveFix> found = [];
        if (LiveRestoreSweep.IsTestName((string?)now["nick"]))
        {
            found.Add(new("the member bot's nickname", () => ChangeAsync(new() { ["nick"] = null })));
        }

        if (LiveRestoreServer.IsAhead((string?)now["communication_disabled_until"]))
        {
            found.Add(new("the member bot's timeout", () => ChangeAsync(new() { ["communication_disabled_until"] = null })));
        }

        var flags = (int?)now["flags"] ?? 0;
        if ((flags & (int)GuildUserFlags.BypassesVerification) != 0)
        {
            found.Add(new("the member bot's verification bypass", () => ChangeAsync(new() { ["flags"] = flags & ~(int)GuildUserFlags.BypassesVerification })));
        }

        if ((bool?)now["mute"] == true || (bool?)now["deaf"] == true)
        {
            if (_cannotUnmute)
            {
                warnings.Add("The member bot is still server muted or deafened. Discord lifts that only while it is in a voice channel, which the live test joins.");
            }
            else
            {
                found.Add(new("the member bot's server mute or deafen", UnmuteAsync));
            }
        }

        await AddRolesAsync(found, member, now["roles"] as JsonArray);
        return found;

        Task ChangeAsync(JsonObject body) => discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}/members/{member}", body);

        async Task UnmuteAsync()
        {
            try
            {
                await ChangeAsync(new() { ["mute"] = false, ["deaf"] = false });
            }
            catch (RestException e) when (e.Error?.Code == NotInVoice)
            {
                // Not a change that was made, so it is thrown on; the next look warns in its place.
                _cannotUnmute = true;
                throw;
            }
        }
    }

    /// <summary>Adds a change for each of the test's roles that the member bot holds.</summary>
    /// <param name="found">Where the changes go.</param>
    /// <param name="member">ID of the member bot.</param>
    /// <param name="held">IDs of its roles.</param>
    /// <returns>A task that finishes when the roles are read.</returns>
    private async Task AddRolesAsync(List<LiveFix> found, ulong member, JsonArray? held)
    {
        if (held is null or { Count: 0 })
        {
            return;
        }

        var ids = held.Select(role => (string?)role).ToHashSet(StringComparer.Ordinal);
        foreach (var role in await discord.ListAsync($"/guilds/{guild}/roles"))
        {
            if ((string?)role["id"] is { } id && ids.Contains(id) && LiveRestoreSweep.IsTestName((string?)role["name"]))
            {
                found.Add(new("a role of the live test held by the member bot", () => discord.DeleteAsync($"/guilds/{guild}/members/{member}/roles/{id}")));
            }
        }
    }

    /// <summary>Lifts a ban of the ban target, which must be a bot.</summary>
    /// <param name="target">ID of the ban target.</param>
    /// <returns>The change, when it is banned.</returns>
    private async Task<IReadOnlyList<LiveFix>> BanAsync(ulong target)
    {
        if (await discord.FindAsync($"/guilds/{guild}/bans/{target}") is not { } ban)
        {
            return [];
        }

        if ((bool?)ban["user"]?["bot"] != true)
        {
            warnings.Add("CHORDLY_LIVE_BAN_USER_ID names a banned account that is not a bot, so the ban was left.");
            return [];
        }

        return [new("the ban of the ban target", () => discord.DeleteAsync($"/guilds/{guild}/bans/{target}"))];
    }
}
