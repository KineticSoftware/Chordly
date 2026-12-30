using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Chordly.Tests.Live;

/// <summary>
/// What the live test makes under its own name, and the way to remove it. Every name is checked here, strictly, so that nothing
/// else is ever deleted. Invites, webhooks, threads and stage instances go with their channel.
/// </summary>
/// <param name="discord">The test bot.</param>
/// <param name="guild">ID of the server.</param>
internal sealed partial class LiveRestoreSweep(LiveRestoreDiscord discord, ulong guild)
{
    private const int CategoryType = 4;

    /// <summary>One part for each kind of thing.</summary>
    /// <returns>The parts.</returns>
    public IEnumerable<LivePart> Parts()
    {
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
        yield return new("application emoji", ApplicationEmojiAsync);
        yield return new("stickers", () => LookAsync(
            "a sticker of the live test",
            () => discord.ListAsync($"/guilds/{guild}/stickers"),
            "id",
            id => discord.DeleteAsync($"/guilds/{guild}/stickers/{id}")));
        yield return new("sounds", () => LookAsync(
            "a sound of the live test",
            () => ItemsAsync($"/guilds/{guild}/soundboard-sounds"),
            "sound_id",
            id => discord.DeleteAsync($"/guilds/{guild}/soundboard-sounds/{id}")));
        yield return new("channels", () => LookAsync(
            "a channel of the live test",
            ChannelsAsync,
            "id",
            id => discord.DeleteAsync($"/channels/{id}")));
        yield return new("roles", () => LookAsync(
            "a role of the live test",
            RolesAsync,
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

    /// <summary>The application emoji, which belong to the bot and not to the server.</summary>
    /// <returns>A deletion for each of the test's.</returns>
    private async Task<IReadOnlyList<LiveFix>> ApplicationEmojiAsync()
    {
        var application = (string?)(await discord.ObjectAsync($"/applications/@me"))["id"];
        return await LookAsync(
            "an application emoji of the live test",
            () => ItemsAsync($"/applications/{application}/emojis"),
            "id",
            id => discord.DeleteAsync($"/applications/{application}/emojis/{id}"));
    }

    /// <summary>A list that Discord sends inside an object.</summary>
    /// <param name="route">The route.</param>
    /// <returns>The list's objects.</returns>
    private async Task<IReadOnlyList<JsonObject>> ItemsAsync(FormattableString route)
        => (await discord.ObjectAsync(route))["items"] is JsonArray items ? [.. items.OfType<JsonObject>()] : throw new LiveRestoreException("Discord sent no list.");

    /// <summary>The channels, with categories last, so that what is in one does not move out of it first.</summary>
    /// <returns>The channels.</returns>
    private async Task<IReadOnlyList<JsonObject>> ChannelsAsync()
        => [.. (await discord.ListAsync($"/guilds/{guild}/channels")).OrderBy(channel => (int?)channel["type"] == CategoryType)];

    /// <summary>The roles a bot may delete: not those of integrations.</summary>
    /// <returns>The roles.</returns>
    private async Task<IReadOnlyList<JsonObject>> RolesAsync()
        => [.. (await discord.ListAsync($"/guilds/{guild}/roles")).Where(role => (bool?)role["managed"] != true)];

    [GeneratedRegex(@"\Achordly[-_]live(?:[-_ ]|\z)")]
    private static partial Regex TestName();
}
