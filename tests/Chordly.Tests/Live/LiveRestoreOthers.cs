using System.Text.Json.Nodes;
using NetCord;

namespace Chordly.Tests.Live;

/// <summary>What the live test does to the two bots that stand in for other people: the member bot's state, and a ban of the ban target. No bot is ever kicked or banned here.</summary>
/// <param name="discord">The test bot that puts them back.</param>
/// <param name="guild">ID of the server.</param>
/// <param name="bots">IDs of all the test bots.</param>
/// <param name="warnings">Where warnings go.</param>
internal sealed class LiveRestoreOthers(LiveRestoreDiscord discord, ulong guild, IReadOnlyList<ulong> bots, ISet<string> warnings)
{
    /// <summary>The member bot and the ban target, when they are named.</summary>
    /// <param name="member">User ID of the member bot, or null.</param>
    /// <param name="banTarget">User ID of the ban target, or null.</param>
    /// <returns>The parts.</returns>
    public IEnumerable<LivePart> Parts(ulong? member, ulong? banTarget)
    {
        if (member is null)
        {
            warnings.Add("CHORDLY_LIVE_MEMBER_TOKEN is not set, so the member bot was not looked at.");
        }

        if (banTarget is null)
        {
            warnings.Add("CHORDLY_LIVE_BAN_USER_ID is not set, so the ban target was not looked at.");
        }

        if (IsTestBot(member) || IsTestBot(banTarget) || (banTarget is not null && banTarget == member))
        {
            warnings.Add("Two of the test bots, the member bot and the ban target are one account, so the last two were left alone.");
            yield break;
        }

        if (member is { } someone)
        {
            LiveRestoreMute mute = new(discord, guild, someone, "the member bot", warnings);
            yield return new("the member bot", () => MemberAsync(someone, mute));
        }

        if (banTarget is { } target)
        {
            yield return new("the ban target", () => BanAsync(target));
        }
    }

    /// <summary>Whether an account is one of the test bots.</summary>
    /// <param name="user">User ID of the account, or null.</param>
    /// <returns>True when it is.</returns>
    private bool IsTestBot(ulong? user) => user is { } id && bots.Contains(id);

    /// <summary>The member bot as it was added: no test nickname, no timeout, no verification bypass and none of the test's roles.</summary>
    /// <param name="member">ID of the member bot.</param>
    /// <param name="mute">Looks at its server mute.</param>
    /// <returns>The changes.</returns>
    private async Task<IReadOnlyList<LiveFix>> MemberAsync(ulong member, LiveRestoreMute mute)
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

        mute.Add(found, now);
        await AddRolesAsync(found, member, now["roles"] as JsonArray);
        return found;

        Task ChangeAsync(JsonObject body) => discord.SendAsync(HttpMethod.Patch, $"/guilds/{guild}/members/{member}", body);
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
