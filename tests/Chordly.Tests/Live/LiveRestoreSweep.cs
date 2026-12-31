using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Chordly.Tests.Live;

/// <summary>
/// What the live test makes under its own name, and the way to remove it. Every name is checked here, strictly, so that nothing
/// else is ever deleted. Invites, webhooks, threads and stage instances go with their channel.
/// </summary>
/// <param name="bots">The test bots. The first removes what is the server's, but for a channel that only another one sees.</param>
/// <param name="guild">ID of the server.</param>
internal sealed partial class LiveRestoreSweep(IReadOnlyList<LiveRestoreAccount> bots, ulong guild)
{
    private const int CategoryType = 4;

    /// <summary>One part for each kind of thing.</summary>
    /// <returns>The parts.</returns>
    public IEnumerable<LivePart> Parts()
    {
        var discord = bots[0].Discord;
        yield return new("AutoMod rules", () => LookAsync(
            "an AutoMod rule of the live test",
            () => discord.ListAsync($"/guilds/{guild}/auto-moderation/rules"),
            "id",
            id => discord.DeleteAsync($"/guilds/{guild}/auto-moderation/rules/{id}")));
        yield return new("events", () => LookAsync(
            "an event of the live test",
            () => discord.ListAsync($"/guilds/{guild}/scheduled-events"),
            "id",
            id => discord.DeleteAsync($"/guilds/{guild}/scheduled-events/{id}")));
        yield return new("templates", () => LookAsync(
            "a template of the live test",
            () => discord.ListAsync($"/guilds/{guild}/templates"),
            "code",
            code => discord.DeleteAsync($"/guilds/{guild}/templates/{code}")));
        yield return new("server emoji", () => LookAsync(
            "an emoji of the live test",
            () => discord.ListAsync($"/guilds/{guild}/emojis"),
            "id",
            id => discord.DeleteAsync($"/guilds/{guild}/emojis/{id}")));
        foreach (var bot in bots)
        {
            yield return new(bot.Who + "'s application emoji", () => ApplicationEmojiAsync(bot));
        }

        yield return new("stickers", () => LookAsync(
            "a sticker of the live test",
            () => discord.ListAsync($"/guilds/{guild}/stickers"),
            "id",
            id => discord.DeleteAsync($"/guilds/{guild}/stickers/{id}")));
        yield return new("sounds", () => LookAsync(
            "a sound of the live test",
            () => ItemsAsync(discord, $"/guilds/{guild}/soundboard-sounds"),
            "sound_id",
            id => discord.DeleteAsync($"/guilds/{guild}/soundboard-sounds/{id}")));

        yield return new("channels", ChannelsAsync);

        // A bot may not delete the role of an integration.
        yield return new("roles", () => LookAsync(
            "a role of the live test",
            async () => [.. (await discord.ListAsync($"/guilds/{guild}/roles")).Where(role => (bool?)role["managed"] != true)],
            "id",
            id => discord.DeleteAsync($"/guilds/{guild}/roles/{id}")));
    }

    /// <summary>
    /// Whether a name is one the live test gives: <c>chordly-live</c> or <c>chordly_live</c>, alone or followed by a dash, an
    /// underscore or a space and more. A name that only starts with the same letters is not.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it is the test's.</returns>
    internal static bool IsTestName(string? name) => name is not null && TestName().IsMatch(name);

    /// <summary>Lists one kind of thing and picks what has the test's name.</summary>
    /// <param name="what">What one of them is called in the report.</param>
    /// <param name="list">Reads them.</param>
    /// <param name="key">The field that names one to Discord.</param>
    /// <param name="delete">Deletes one.</param>
    /// <returns>A deletion for each.</returns>
    private static async Task<IReadOnlyList<LiveFix>> LookAsync(
        string what, Func<Task<IReadOnlyList<JsonObject>>> list, string key, Func<string, Task> delete)
    {
        List<LiveFix> found = [];
        foreach (var item in await list())
        {
            if (IsTestName((string?)item["name"]) && (string?)item[key] is { } id)
            {
                found.Add(new(what, () => delete(id)));
            }
        }

        return found;
    }

    /// <summary>
    /// The channels. The live test hides one from everybody but the bot that runs, and Discord leaves such a channel out of the list
    /// of any other bot and does not let it delete the channel. So every bot is asked, and a channel is deleted by the first that sees it.
    /// </summary>
    /// <returns>A deletion for each of the test's, categories last, so that what is in one does not move out of it first.</returns>
    private async Task<IReadOnlyList<LiveFix>> ChannelsAsync()
    {
        List<LiveFix> found = [], categories = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var bot in bots)
        {
            foreach (var channel in await bot.Discord.ListAsync($"/guilds/{guild}/channels"))
            {
                if (IsTestName((string?)channel["name"]) && (string?)channel["id"] is { } id && seen.Add(id))
                {
                    var what = bot == bots[0] ? "a channel of the live test" : $"a channel of the live test that only {bot.Who} sees";
                    ((int?)channel["type"] == CategoryType ? categories : found).Add(new(what, () => bot.Discord.DeleteAsync($"/channels/{id}")));
                }
            }
        }

        found.AddRange(categories);
        return found;
    }

    /// <summary>The application emoji, which belong to the bot and not to the server.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>A deletion for each of the test's.</returns>
    private static async Task<IReadOnlyList<LiveFix>> ApplicationEmojiAsync(LiveRestoreAccount bot)
    {
        var application = (string?)(await bot.Discord.ObjectAsync($"/applications/@me"))["id"];
        return await LookAsync(
            bot.Who + "'s application emoji of the live test",
            () => ItemsAsync(bot.Discord, $"/applications/{application}/emojis"),
            "id",
            id => bot.Discord.DeleteAsync($"/applications/{application}/emojis/{id}"));
    }

    /// <summary>A list that Discord sends inside an object.</summary>
    /// <param name="bot">The bot that asks.</param>
    /// <param name="route">The route.</param>
    /// <returns>The list's objects.</returns>
    private static async Task<IReadOnlyList<JsonObject>> ItemsAsync(LiveRestoreDiscord bot, FormattableString route)
        => (await bot.ObjectAsync(route))["items"] is JsonArray items ? [.. items.OfType<JsonObject>()] : throw new LiveRestoreException("Discord sent no list.");

    [GeneratedRegex(@"\Achordly[-_]live(?:[-_ ]|\z)")]
    private static partial Regex TestName();
}
