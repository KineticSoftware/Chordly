using System.Globalization;
using Chordly.Access;
using Chordly.Webhooks;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The live checks of the message tools: messages, reactions, polls, pins, publishing, the server-wide search, and what is read
/// without the Message Content intent.
/// </summary>
public partial class LiveSmokeTests
{
    private const string MessagesPrefix = Prefix + "-messages";

    /// <summary>The name of the emoji and the sticker made here, which can have no hyphen.</summary>
    private const string MessagesExpression = "chordly_live_msg";

    /// <summary>How many pins one channel gets: one more than the 50 that Discord once allowed.</summary>
    private const int ManyPins = 51;

    /// <summary>What the message checks share.</summary>
    /// <param name="Run">The run.</param>
    /// <param name="Rest">The test bot's own client, for what no tool can do or show.</param>
    /// <param name="Bot">ID of the bot.</param>
    /// <param name="Category">The category their channels are in.</param>
    /// <param name="Main">The channel most of them use.</param>
    /// <param name="Hook">The URL of a webhook of that channel.</param>
    /// <param name="Role">A role anyone may mention.</param>
    /// <param name="Sticker">A sticker of the server, or null when none could be made.</param>
    /// <param name="Word">A word only this run uses.</param>
    private sealed record MessagePlace(LiveRun Run, RestClient Rest, string Bot, string Category, string Main, string Hook, string Role, string? Sticker, string Word)
    {
        /// <summary>A reason for the audit log that is not plain ASCII and that no earlier run gave.</summary>
        public string Reason => "Prüfung ✓ 確認 " + Word;
    }

    /// <summary>What the message steps leave for the end.</summary>
    /// <param name="At">What they share.</param>
    /// <param name="News">The post to read without the Message Content intent, or null when none arrived.</param>
    private sealed record MessagesLeft(MessagePlace At, NewsPost? News);

    /// <summary>A post that a followed channel published, and what was sent after it.</summary>
    /// <param name="Source">The channel it was posted in.</param>
    /// <param name="Channel">The channel it was published to.</param>
    /// <param name="Message">The copy there, which the bot did not write.</param>
    /// <param name="Word">A word it has.</param>
    /// <param name="Content">Texts from its text, file and embed.</param>
    /// <param name="Webhook">A webhook's message in the main channel, or null when it could not be sent.</param>
    /// <param name="Mention">Another there, which mentions the bot, or null.</param>
    private sealed record NewsPost(string Source, string Channel, string Message, string Word, string[] Content, string? Webhook, string? Mention);

    /// <summary>The messages a search looks for, by what they are, in the order they were sent.</summary>
    /// <param name="Channel">The channel they are in.</param>
    /// <param name="Word">The word all of them but the forward have.</param>
    /// <param name="Near">Two more words of the first message, with four others between them.</param>
    /// <param name="Ids">Their IDs.</param>
    /// <param name="Forward">A forward, which has no text of its own.</param>
    /// <param name="AgeRestricted">A message in an age-restricted channel.</param>
    /// <param name="AgeRestrictedChannel">That channel.</param>
    private sealed record SearchSeeds(string Channel, string Word, string Near, OrderedDictionary<string, string> Ids, string Forward, string AgeRestricted, string AgeRestrictedChannel);

    /// <summary>Every message step but those with the Message Content intent off, which come when nothing else reads messages.</summary>
    /// <returns>What those steps need and what is to be deleted after them, or null when the checks could not be made.</returns>
    private static async Task<MessagesLeft?> CoverMessagesAsync(LiveRun run, RestClient rest, string bot)
    {
        var category = IdIn(await run.CallAsync("save_channel", "a category for the message checks", ("name", MessagesPrefix + "-category"), ("type", "category")));
        var main = await MessageChannelAsync(run, category, "main");
        var many = await MessageChannelAsync(run, category, "many");
        var role = IdIn(await run.CallAsync("save_role", "a role to mention", ("name", MessagesPrefix + "-role"), ("mentionable", true)));
        var hook = main is null ? null : IdIn(await run.CallAsync("save_webhook", "for the message checks", ("channelId", main), ("name", MessagesPrefix)), HookUrl());
        var sticker = IdIn(await run.CallAsync("save_expression", "a sticker to send", ("kind", "sticker"), ("name", MessagesExpression), ("image", LiveFiles.Png(320)), ("tags", "test")));
        if (category is null || main is null || many is null || role is null || hook is null)
        {
            run.Fail("send_message", "the message checks", "They were not made: a channel, the role or the webhook they need is missing.");
            return null; // the sweep removes what there is
        }

        var at = new MessagePlace(run, rest, bot, category, main, hook, role, sticker, LiveMessages.NewWord());

        // Discord takes about one message a second in a channel, so this one is filled while the other checks go on.
        var filling = FillAsync(at, many);
        try
        {
            SearchSeeds? seeds = null;
            NewsPost? news = null;
            await SectionAsync(run, "search_messages", "messages to search for", async () => seeds = await SeedSearchAsync(at));

            // Discord slows server-wide searches down after about twenty, so the many of them go on beside the rest.
            await run.SideBySideAsync(
                ("Messages, server-wide search", lane => seeds is null ? Task.CompletedTask : SectionAsync(lane, "search_messages", "server-wide", () => SearchingAsync(at with { Run = lane }, seeds))),
                ("Messages, the rest", async lane => news = await EachChannelAsync(at with { Run = lane }, many, filling)));
            return new MessagesLeft(at, news);
        }
        finally
        {
            await filling;
        }
    }

    /// <summary>The steps that stay within a channel, and the post that a followed channel gets.</summary>
    /// <returns>That post, or null when none arrived.</returns>
    private static async Task<NewsPost?> EachChannelAsync(MessagePlace at, string many, Task<(string? Last, string Problem)> filling)
    {
        var run = at.Run;
        NewsPost? news = null;
        await SectionAsync(run, "send_message", "the options of a message", () => SendingAsync(at));
        await SectionAsync(run, "edit_message", "embeds and other people's messages", () => EditingAsync(at));
        await SectionAsync(run, "delete_message", "in bulk and other people's", () => DeletingAsync(at));
        await SectionAsync(run, "read_messages", "its modes", () => ReadingAsync(at));
        await SectionAsync(run, "read_messages", "webhook messages", () => WebhookMessagesAsync(at));
        await SectionAsync(run, "add_reaction", "custom emoji and removing", () => ReactionsAsync(at));
        await SectionAsync(run, "end_poll", "polls", () => PollsAsync(at));
        await SectionAsync(run, "follow_announcement_channel", "following and publishing", async () => news = await NewsAsync(at));
        await SectionAsync(run, "pin_message", "more than 50 pins", () => ManyAsync(at, many, filling));
        return news;
    }

    /// <summary>Deletes what the message steps still had to keep.</summary>
    private static async Task RemoveMessagesAsync(MessagesLeft left)
    {
        var (run, category, main, role, sticker) = (left.At.Run, left.At.Category, left.At.Main, left.At.Role, left.At.Sticker);
        if (left.News is { } news)
        {
            await run.RemoveAsync("delete_channel", "the channel that follows", ("channelId", news.Channel));
            await run.RemoveAsync("delete_channel", "the channel with news", ("channelId", news.Source));
        }

        await run.RemoveAsync("delete_channel", "the main channel of the message checks", ("channelId", main));
        await run.RemoveAsync("delete_role", "the role to mention", ("roleId", role));
        if (sticker is not null)
        {
            await run.RemoveAsync("delete_expression", "the sticker to send", ("kind", "sticker"), ("id", sticker));
        }

        await run.RemoveAsync("delete_channel", "the category of the message checks", ("channelId", category));
    }

    /// <summary>Makes some checks. When Discord refuses something they do without a tool, that is one failed line and the run goes on.</summary>
    private static async Task SectionAsync(LiveRun run, string tool, string what, Func<Task> checks)
    {
        try
        {
            await checks();
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            run.Fail(tool, what, "The checks stopped at a request made without a tool: " + e.Message);
        }
    }

    private static async Task<string?> MessageChannelAsync(LiveRun run, string? category, string name, string type = "text", bool nsfw = false)
        => IdIn(await run.CallAsync("save_channel", $"a channel for the message checks: {name}", ("name", $"{MessagesPrefix}-{name}"), ("type", type), ("categoryId", category), ("nsfw", nsfw ? true : null)));

    private static ulong Number(string id) => ulong.Parse(id, CultureInfo.InvariantCulture);

    private static async Task<string?> SendAsync(LiveRun run, string step, string channel, params (string, object?)[] parts)
        => IdIn(await run.CallAsync("send_message", step, [("channelId", channel), .. parts]), MessageId());

    private static async Task<string?> HookAsync(LiveRun run, string step, string url, params (string, object?)[] parts)
        => IdIn(await run.CallAsync("send_webhook_message", step, [("webhookUrl", url), .. parts]), MessageId());

    /// <summary>A message as Discord has it.</summary>
    private static Task<RestMessage> MessageAsync(MessagePlace at, string channel, string message)
        => at.Rest.GetMessageAsync(Number(channel), Number(message), cancellationToken: LiveStop.Token);

    private static async Task<string> PostAsync(MessagePlace at, string channel, MessageProperties message)
        => (await at.Rest.SendMessageAsync(Number(channel), message, cancellationToken: LiveStop.Token)).Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>What <c>send_message</c> can add to a message, and who it can ping.</summary>
    private static async Task SendingAsync(MessagePlace at)
    {
        var (run, channel) = (at.Run, at.Main);
        if (await SendAsync(run, "without link previews or a notification", channel, ("content", "quiet https://example.com/"), ("suppressEmbeds", true), ("silent", true)) is { } quiet)
        {
            var flags = (await MessageAsync(at, channel, quiet)).Flags;
            run.Check("send_message", "a quiet message has both flags", flags.HasFlag(MessageFlags.SuppressEmbeds | MessageFlags.SuppressNotifications), $"Its flags are {flags}.");
        }

        if (at.Sticker is { } sticker)
        {
            if (await SendAsync(run, "a sticker of the server, with no text", channel, ("stickerIds", sticker)) is { } stuck)
            {
                var sent = (await MessageAsync(at, channel, stuck)).Stickers.Select(s => s.Id).ToArray();
                run.Check("send_message", "the message has the sticker", sent.SequenceEqual([Number(sticker)]), $"It has {sent.Length} stickers.");
            }

            // The ID of any sticker in Discord's own packs will do.
            var standard = IdIn(await run.QuietAsync("get_expressions", ("kind", "sticker"), ("scope", "standard"))) ?? NoSuchId;
            if (await SendAsync(run, "a sticker of the server and one of Discord's own", channel, ("stickerIds", $"{sticker},{standard}")) is { } both)
            {
                var sent = (await MessageAsync(at, channel, both)).Stickers.Select(s => s.Id).Order().ToArray();
                run.Check("send_message", "the message has both stickers", sent.SequenceEqual(new[] { Number(sticker), Number(standard) }.Order()), $"It has {sent.Length} stickers.");
            }
        }

        if (await SendAsync(run, "an embed with every part", channel, ("embed", LiveMessages.FullEmbed)) is { } full)
        {
            await run.ExpectAsync("read_messages", "an embed with every part", LiveMessages.FullEmbedShown, ("channelId", channel), ("messageId", full));
            var embed = (await MessageAsync(at, channel, full)).Embeds.SingleOrDefault();
            run.Check("send_message", "the colour and the inline field of an embed", embed?.Color?.RawValue == LiveMessages.EmbedColor && embed.Fields.Select(f => f.Inline).SequenceEqual([true, false]), "Discord has another colour or other fields.");
        }

        var pinging = $"@everyone @here <@&{at.Role}> <@{at.Bot}>";
        await PingsUsersOnlyAsync(at, "send_message", await SendAsync(run, "mentions of everyone, a role and a user", channel, ("content", pinging)));
        await PingsUsersOnlyAsync(at, "send_webhook_message", await HookAsync(run, "mentions of everyone, a role and a user", at.Hook, ("message", pinging)));
        if (await SendAsync(run, "a message to be edited to ping", channel, ("content", "nobody is mentioned yet")) is { } edited
            && await run.CallAsync("edit_message", "mentions of everyone, a role and a user", ("channelId", channel), ("messageId", edited), ("content", pinging)) is not null)
        {
            await PingsUsersOnlyAsync(at, "edit_message", edited);
        }
    }

    /// <summary>Checks that a message in the main channel that names @everyone, @here, a role and the bot mentions only the bot.</summary>
    private static async Task PingsUsersOnlyAsync(MessagePlace at, string tool, string? message)
    {
        if (message is null)
        {
            return; // the failed call is in the report
        }

        var sent = await MessageAsync(at, at.Main, message);
        at.Run.Check(
            tool,
            "only the user is mentioned",
            !sent.MentionEveryone && sent.MentionedRoleIds.Count == 0 && sent.MentionedUsers.Select(user => user.Id).SequenceEqual([Number(at.Bot)]),
            $"Mentions everyone: {sent.MentionEveryone}, roles: {sent.MentionedRoleIds.Count}, users: {sent.MentionedUsers.Count}.");
    }

    private static async Task EditingAsync(MessagePlace at)
    {
        var (run, channel) = (at.Run, at.Main);
        if (await SendAsync(run, "a message to give an embed", channel, ("content", "it gets an embed")) is { } message)
        {
            (string, object?)[] one = [("channelId", channel), ("messageId", message)];
            await run.CallAsync("edit_message", "a new embed", [.. one, ("embed", new { title = "Added later", description = "By an edit" })]);
            await run.ExpectAsync("read_messages", "text kept, embed added", ["it gets an embed", "Embed: `Added later`"], one);
            await run.CallAsync("edit_message", "another embed", [.. one, ("embed", new { title = "In its place" })]);
            await run.ExpectAsync("read_messages", "the embed that took its place", ["Embed: `In its place`"], one);
            await run.LacksAsync("read_messages", "the embed that was replaced", ["Added later"], one);
            await run.CallAsync("edit_message", "an embed with every part", [.. one, ("embed", LiveMessages.FullEmbed)]);
            await run.ExpectAsync("read_messages", "an edited embed with every part", LiveMessages.FullEmbedShown, one);
            await run.CallAsync("edit_message", "hide the embed", [.. one, ("suppressEmbeds", true)]);
            await run.LacksAsync("read_messages", "a hidden embed", ["Embed:"], one);
            await run.CallAsync("edit_message", "show the embed again", [.. one, ("suppressEmbeds", false)]);
            await run.ExpectAsync("read_messages", "an embed shown again", ["Embed: `Every part`"], one);
        }

        if (await HookAsync(run, "a message that is not the bot's", at.Hook, ("message", "from a webhook")) is { } theirs)
        {
            const string Why = "only the author of a message can change its text.";
            await run.RefusalAsync("edit_message", "a webhook's message, as the bot", Why, ["Discord error 50005"], ("channelId", channel), ("messageId", theirs), ("content", "changed"));
        }
    }

    /// <summary>How often a channel is read, three seconds apart, before a message that was deleted must be off its list.</summary>
    private const int DeletedTries = 5;

    private static async Task DeletingAsync(MessagePlace at)
    {
        var (run, channel) = (at.Run, at.Main);
        List<string> ids = [];
        for (var i = 1; i <= 4; i++)
        {
            if (await SendAsync(run, $"message {i} for a bulk delete", channel, ("content", $"bulk {i}")) is not { } id)
            {
                return;
            }

            ids.Add(id);
        }

        var (kept, gone) = (ids[3], ids[..3].ToArray());
        await run.CallAsync("delete_message", "three at once", ("channelId", channel), ("messageIds", gone), ("reason", at.Reason));
        // Discord can still list a message for a moment after it was deleted (F-063).
        await run.JudgeAsync("read_messages", "without the three", answer => LiveMessages.Problem(answer, [kept], gone), tries: DeletedTries, ("channelId", channel));
        await run.ExpectSoonAsync("get_audit_log", "the reason of a bulk delete", [LiveMessages.Reason(at.Reason)], ("userId", at.Bot), ("actionType", "MessageBulkDelete"), ("limit", 10));

        // An ID made for the time it stands for is enough: Discord goes by the ID, and the run cannot have a message that old.
        var old = LiveMessages.IdAt(DateTimeOffset.UtcNow.AddDays(-15));
        const string TooOld = "Discord refuses a whole bulk delete when one of the messages is older than two weeks.";
        await run.RefusalAsync("delete_message", "in bulk, one older than 14 days", TooOld, ["Discord API error 400", "Discord error 50034"], ("channelId", channel), ("messageIds", new[] { kept, old }));
        await run.JudgeAsync("read_messages", "the newer one was not deleted either", answer => LiveMessages.Problem(answer, [kept], []), tries: 1, ("channelId", channel));

        var theirs = await HookAsync(run, "a message to delete as the bot", at.Hook, ("message", "deleted by the bot"));
        var theirsToo = await HookAsync(run, "a message the bot may not delete", at.Hook, ("message", "not deleted by the bot"));
        if (theirs is null || theirsToo is null)
        {
            return;
        }

        await run.CallAsync("delete_message", "a webhook's message, as the bot", ("channelId", channel), ("messageId", theirs));
        await run.JudgeAsync("read_messages", "without the webhook's message", answer => LiveMessages.Problem(answer, [theirsToo, kept], [theirs]), tries: DeletedTries, ("channelId", channel));

        (string, object?)[] own = [("channelId", channel), ("targetType", "member"), ("targetId", at.Bot)];
        if (await run.CallAsync("set_channel_permissions", "take Manage Messages from the bot", [.. own, ("denyPermissions", "MANAGE_MESSAGES")]) is null)
        {
            return;
        }

        // A delete that Discord let through could not be tried again, so it is made once Discord shows the change.
        await run.LacksAsync("get_permissions", "of the bot, without Manage Messages", ["Manage Messages"], ("memberId", at.Bot), ("channelId", channel));
        const string Why = "without Manage Messages the bot can only delete its own messages.";
        await run.RefusalAsync("delete_message", "a webhook's message, without Manage Messages", Why, ["Discord error 50013", "Manage Messages"], ("channelId", channel), ("messageId", theirsToo));
        await run.CallAsync("delete_message", "its own, without Manage Messages", ("channelId", channel), ("messageId", kept));
        await run.JudgeAsync("read_messages", "what it could and could not delete", answer => LiveMessages.Problem(answer, [theirsToo], [kept]), tries: DeletedTries, ("channelId", channel));
        await run.CallAsync("remove_channel_permissions", "give Manage Messages back", own);
    }

    /// <summary>Reads a channel that holds nothing but what is sent here, so that the messages in each answer are known.</summary>
    private static async Task ReadingAsync(MessagePlace at)
    {
        var run = at.Run;
        if (await MessageChannelAsync(run, at.Category, "read") is not { } channel)
        {
            return;
        }

        List<string> ids = [];
        for (var i = 1; i <= 6; i++)
        {
            // The sixth answers the first.
            if (await SendAsync(run, $"message {i} to read", channel, ("content", $"to read {i}"), ("replyToMessageId", i == 6 ? ids[0] : null)) is not { } id)
            {
                return;
            }

            ids.Add(id);
        }

        var reply = ids[5];
        Task<bool> Lists(string step, string[] expected, params (string, object?)[] arguments)
            => run.JudgeAsync("read_messages", step, answer => LiveMessages.OrderProblem(answer, expected), tries: 1, [("channelId", channel), .. arguments]);

        await Lists("the latest two", [reply, ids[4]], ("count", 2));
        await Lists("two before one", [ids[2], ids[1]], ("before", ids[3]), ("count", 2));
        await Lists("after one", [reply, ids[4], ids[3]], ("after", ids[2]));
        await Lists("around one", [ids[3], ids[2], ids[1]], ("around", ids[2]), ("count", 3));
        await Lists("replies to one", [reply], ("repliesToMessageId", ids[0]));
        await run.ExpectAsync("read_messages", "replies to one that has none", [LiveMessages.NoReplies(ids[4])], ("channelId", channel), ("repliesToMessageId", ids[4]));
        await run.ExpectAsync("read_messages", "a reply in a list", [LiveMessages.ReplyTo(ids[0])], ("channelId", channel), ("count", 1));
        await run.ExpectAsync("read_messages", "a reply, with what it answers", [LiveMessages.ReplyTo(ids[0]), "to read 6", "**Replying to:**", "to read 1"], ("channelId", channel), ("messageId", reply));

        using var file = new MemoryStream("chordly live test"u8.ToArray());
        var long1 = await PostAsync(at, channel, LiveMessages.WithFile("a file and a long embed", "chordly-read.txt", file, "Long", LiveMessages.LongText));
        await run.ExpectAsync("read_messages", "a file and a long embed in a list", ["Attachments:", LiveMessages.ReadFile, "Embed: `Long`", "`…"], ("channelId", channel), ("count", 1));
        await run.LacksAsync("read_messages", "the end of a long embed in a list", [LiveMessages.LongEnd], ("channelId", channel), ("count", 1));
        await run.ExpectAsync("read_messages", "a file and a long embed in full", ["**Attachments:**", LiveMessages.ReadFile, "Proxy URL: ", LiveMessages.LongEnd], ("channelId", channel), ("messageId", long1));
        await run.ExpectAsync("search_messages", "a channel, for text only an embed has", [LiveMessages.NoMatch("filling", 7)], ("channelId", channel), ("searchText", "filling"));
        await run.JudgeAsync("search_messages", "a channel's latest three messages", answer => LiveMessages.OrderProblem(answer, [reply, ids[4]]), tries: 1, ("channelId", channel), ("searchText", "TO READ"), ("limit", 3));

        // With the bot's only pin gone the channel has none, so this holds whatever Discord allows at most.
        (string, object?)[] pin = [("channelId", channel), ("messageId", ids[1])];
        await run.CallAsync("pin_message", "with a reason", [.. pin, ("reason", at.Reason)]);
        await run.JudgeAsync("read_messages", "the one pinned message", answer => LiveMessages.OrderProblem(answer, [ids[1]]), tries: 1, ("channelId", channel), ("pinned", true));
        await run.CallAsync("pin_message", "unpin with a reason", [.. pin, ("pinned", false), ("reason", at.Reason)]);
        await run.ExpectAsync("read_messages", "no pinned message", [LiveMessages.NoPins], ("channelId", channel), ("pinned", true));
        foreach (var action in (string[])["MessagePin", "MessageUnpin"])
        {
            // The channel filled in the background adds pins of its own to the log, so ten entries could be too few.
            await run.ExpectSoonAsync("get_audit_log", "the reason of a " + action, [LiveMessages.Reason(at.Reason)], ("userId", at.Bot), ("actionType", action), ("limit", 100));
        }

        await run.RemoveAsync("delete_channel", "the channel that was read", ("channelId", channel));
    }

    /// <summary>A webhook's messages, read, changed and deleted with its own URL, in its channel and in a thread.</summary>
    private static async Task WebhookMessagesAsync(MessagePlace at)
    {
        var run = at.Run;
        var thread = IdIn(await run.CallAsync("create_thread", "for a webhook", ("channelId", at.Main), ("name", MessagesPrefix + "-thread")));
        foreach (var (place, threadId) in new[] { ("in its channel", null), ("in a thread", thread) })
        {
            (string, object?)[] into = threadId is null ? [] : [("threadId", threadId)];
            if (await HookAsync(run, "a message " + place, at.Hook, [("message", "sent " + place), .. into]) is not { } message)
            {
                continue;
            }

            (string, object?)[] it = [("webhookUrl", at.Hook), ("messageId", message), .. into];
            const string Unknown = "Discord error 10008";
            await run.ExpectAsync("read_messages", $"a webhook's message {place}", ["sent " + place], it);
            await run.CallAsync("edit_message", $"a webhook's message {place}", [.. it, ("content", "changed " + place)]);
            await run.ExpectAsync("read_messages", $"a webhook's changed message {place}", ["changed " + place], it);
            if (threadId is not null)
            {
                await run.ExpectAsync("search_messages", "a thread, as the channel", [LiveMessages.OneMatch, "changed " + place], ("channelId", threadId), ("searchText", "changed"));
                await run.RefusalAsync("read_messages", "a webhook's thread message, without its thread", "Discord only finds it with the thread's ID.", [Unknown], it[..2]);
            }

            await run.CallAsync("delete_message", $"a webhook's message {place}", it);
            await run.RefusalAsync("read_messages", $"a webhook's deleted message {place}", "it is no longer there.", [Unknown], it);
        }

        if (thread is not null)
        {
            await run.RemoveAsync("delete_channel", "the thread for a webhook", ("channelId", thread));
        }
    }

    private static async Task ReactionsAsync(MessagePlace at)
    {
        var (run, channel) = (at.Run, at.Main);
        if (await SendAsync(run, "a message to react to", channel, ("content", "react to this")) is not { } message)
        {
            return;
        }

        (string, object?)[] one = [("channelId", channel), ("messageId", message)];
        List<string> shown = [];
        foreach (var emoji in (string[])["👍", "🎉", "🔥"])
        {
            await run.CallAsync("add_reaction", emoji, [.. one, ("emoji", emoji)]);
            shown.Add(emoji + " 1");
        }

        List<(string Scope, string Id)> custom = [];
        foreach (var scope in (string[])["server", "application"])
        {
            if (IdIn(await run.CallAsync("save_expression", $"{scope} emoji to react with", ("kind", "emoji"), ("scope", scope), ("name", MessagesExpression), ("image", LiveFiles.Png(64)))) is not { } id)
            {
                continue;
            }

            custom.Add((scope, id));
            await run.CallAsync("add_reaction", $"{scope} emoji", [.. one, ("emoji", $"{MessagesExpression}:{id}")]);
            shown.Add($"{MessagesExpression}:{id} 1");
        }

        await run.ExpectAsync("read_messages", "every reaction", [.. shown], one);
        string[] who = [$"(ID: {at.Bot})"];
        await run.ExpectAsync("get_reactions", "who sent a normal reaction", who, [.. one, ("emoji", "👍"), ("count", 1), ("type", "normal")]);
        await run.ExpectAsync("get_reactions", "who sent a super reaction", [LiveMessages.NoSuperReaction], [.. one, ("emoji", "👍"), ("type", "super")]);
        foreach (var (scope, id) in custom)
        {
            await run.ExpectAsync("get_reactions", $"who reacted with the {scope} emoji", who, [.. one, ("emoji", $"{MessagesExpression}:{id}")]);
        }

        await run.CallAsync("remove_reaction", "the bot's own", [.. one, ("emoji", "👍")]);
        await run.LacksAsync("read_messages", "without the bot's own reaction", ["👍"], one);
        await run.CallAsync("remove_reaction", "one user's", [.. one, ("emoji", "🎉"), ("scope", "user"), ("userId", at.Bot)]);
        await run.LacksAsync("read_messages", "without the user's reaction", ["🎉"], one);
        await run.ExpectAsync("read_messages", "the reactions that are left", [.. shown[2..]], one);
        await run.CallAsync("remove_reaction", "everyone's with one emoji", [.. one, ("emoji", "🔥"), ("scope", "emoji")]);
        await run.LacksAsync("read_messages", "without that emoji", ["🔥"], one);
        await run.CallAsync("add_reaction", "one more, to remove them all", [.. one, ("emoji", "👍")]);
        await run.CallAsync("remove_reaction", "all", [.. one, ("scope", "all")]);
        await run.LacksAsync("read_messages", "without any reaction", ["Reactions:"], one);
        foreach (var (scope, id) in custom)
        {
            await run.RemoveAsync("delete_expression", $"the {scope} emoji to react with", ("kind", "emoji"), ("scope", scope), ("id", id));
        }
    }

    private static async Task PollsAsync(MessagePlace at)
    {
        var (run, channel) = (at.Run, at.Main);
        string[] answers = ["Yes", "No"];
        var asked = await SendAsync(run, "a poll of two hours", channel, ("poll", new { question = "Two hours?", answers, durationHours = 2, allowMultiselect = true }));
        var plain = await SendAsync(run, "a poll with no settings", channel, ("poll", new { question = "A day?", answers }));
        foreach (var (message, what, hours, multiple) in new[] { (asked, "two hours, several answers", 2, true), (plain, "a day, one answer", 24, false) })
        {
            if (message is null)
            {
                continue;
            }

            var sent = await MessageAsync(at, channel, message);
            var lasts = sent.Poll?.ExpiresAt - sent.CreatedAt;
            run.Check(
                "send_message",
                $"a poll of {what}",
                sent.Poll?.AllowMultiselect == multiple && lasts is { } time && Math.Abs((time - TimeSpan.FromHours(hours)).TotalMinutes) < 5,
                $"It lasts {lasts}; several answers: {sent.Poll?.AllowMultiselect}.");
            string[] shown = [multiple ? "several answers allowed)" : "one answer each)", "\n    1. `Yes`: 0 votes", "\n    2. `No`: 0 votes"];
            await run.ExpectAsync("read_messages", $"a poll of {what}", shown, ("channelId", channel), ("messageId", message));
            await run.ExpectAsync("search_messages", $"a poll of {what}, by its question, in its channel", ["Found 1 matching", .. shown], ("channelId", channel), ("searchText", multiple ? "two hours?" : "a day?"));
        }

        if (asked is not null)
        {
            (string, object?)[] poll = [("channelId", channel), ("messageId", asked)];
            await run.ExpectAsync("get_poll_voters", "at most one, of answer 2", [LiveMessages.NobodyVoted], [.. poll, ("answerId", 2), ("count", 1)]);
            if (await run.CallAsync("end_poll", "a poll of two hours", poll) is not null)
            {
                run.Check("end_poll", "the poll is over", await UntilAsync(async () => HasEnded(await MessageAsync(at, channel, asked))), "Discord still takes votes.");
                await run.ExpectSoonAsync("read_messages", "a poll that is over", ["Poll: `Two hours?` (ended ", "final votes)"], poll);
            }
        }

        if (await HookAsync(run, "a poll that is not the bot's", at.Hook, ("poll", new { question = "Whose?", answers })) is { } theirs)
        {
            // Discord's documentation has no error code for this, so what counts is that it refuses and the poll goes on.
            await run.RefusalAsync("end_poll", "a webhook's poll", "only who asked a poll can end it.", ["Discord API error 4", "Discord error "], ("channelId", channel), ("messageId", theirs));
            run.Check("end_poll", "the webhook's poll goes on", !HasEnded(await MessageAsync(at, channel, theirs)), "Discord ended it.");
        }
    }

    private static bool HasEnded(RestMessage message)
        => message.Poll is { } poll && (poll.Results?.IsFinalized == true || poll.ExpiresAt <= DateTimeOffset.UtcNow);

    /// <summary>
    /// Follows an announcement channel and waits for what it publishes. That message is one the bot did not write, so it is also what
    /// the Message Content intent is checked with.
    /// </summary>
    /// <returns>The post that arrived, or null.</returns>
    private static async Task<NewsPost?> NewsAsync(MessagePlace at)
    {
        var run = at.Run;
        var source = await MessageChannelAsync(run, at.Category, "news", "announcement");
        var target = await MessageChannelAsync(run, at.Category, "followed");
        if (source is null || target is null)
        {
            return null;
        }

        (string, object?)[] follow = [("channelId", source), ("targetChannelId", target)];
        await run.ExpectAsync("follow_announcement_channel", "once", [LiveMessages.Followed], follow);

        const string FileName = "chordly-news.txt", Title = "News embed";
        var word = LiveMessages.NewWord();
        using var file = new MemoryStream("chordly live test"u8.ToArray());
        var post = await PostAsync(at, source, LiveMessages.WithFile("News: " + word, FileName, file, Title, "In the news"));
        await run.CallAsync("publish_message", "to the channel that follows", ("channelId", source), ("messageId", post));
        await run.ExpectSoonAsync("read_messages", "what a followed channel published", [word, FileName, $"Embed: `{Title}`"], ("channelId", target), ("count", 5));

        string? arrived = null;
        await foreach (var message in at.Rest.GetMessagesAsync(Number(target)).Take(5))
        {
            if (message.Flags.HasFlag(MessageFlags.IsCrosspost))
            {
                arrived = message.Id.ToString(CultureInfo.InvariantCulture);
            }
        }

        var published = (await MessageAsync(at, source, post)).Flags.HasFlag(MessageFlags.Crossposted);
        run.Check("publish_message", "it is marked as published, and what arrived as a copy", published && arrived is not null, $"Marked as published: {published}; copy found: {arrived is not null}.");

        await run.ExpectAsync("follow_announcement_channel", "a second time", [LiveMessages.Followed], follow);
        await run.ExpectAsync("get_webhooks", "one for each follow", [LiveMessages.TwoWebhooks], ("channelId", target));
        if (arrived is null)
        {
            await run.RemoveAsync("delete_channel", "the channel that follows", ("channelId", target));
            await run.RemoveAsync("delete_channel", "the channel with news", ("channelId", source));
            return null;
        }

        await SendAsync(run, "the bot's own, for the intent checks", target, ("content", BotsOwn));
        var webhook = await HookAsync(run, "a webhook's, for the intent checks", at.Hook, ("message", "from a webhook"));
        var mention = await HookAsync(run, "one that mentions the bot, for the intent checks", at.Hook, ("message", $"<@{at.Bot}> {Mentioning}"));
        return new NewsPost(source, target, arrived, word, [word, FileName, Title], webhook, mention);
    }

    /// <summary>Texts of messages that show with the Message Content intent off too.</summary>
    private const string BotsOwn = "written by the bot itself", Mentioning = "for the bot to see";

    /// <summary>What Discord hides, and what Chordly says about it, without the Message Content intent.</summary>
    /// <param name="at">What the checks share.</param>
    /// <param name="news">The messages.</param>
    private static async Task ContentIntentAsync(MessagePlace at, NewsPost news)
    {
        const string Notice = LiveMessages.ContentHidden;
        var run = at.Run;
        var (_, channel, message, word, content, webhooks, mention) = news;

        async Task<bool> HiddenAsync(string where, string id) => (await MessageAsync(at, where, id)).Content.Length == 0;

        using var intent = LiveIntent.For(run.Bot);
        try
        {
            await intent.SetContentAsync(on: false);
            var hidden = await UntilAsync(() => HiddenAsync(channel, message));
            var webhooksToo = webhooks is not null && await HiddenAsync(at.Main, webhooks);
            run.Check("read_messages", "Discord hides others' messages, content intent off", hidden, $"The text of a message from a followed channel still shows. Text of a webhook's message hidden: {webhooksToo}.");

            // The servers already running remember for some minutes that the intent is on.
            await run.WithNewServerAsync(async fresh =>
            {
                await fresh.ExpectAsync("read_messages", "a list, content intent off", [BotsOwn, Notice], ("channelId", channel), ("count", 5));
                await fresh.LacksAsync("read_messages", "others' text in a list, content intent off", content, ("channelId", channel), ("count", 5));
                await fresh.ExpectAsync("read_messages", "one, content intent off", [Notice], ("channelId", channel), ("messageId", message));
                await fresh.LacksAsync("read_messages", "others' text in one, content intent off", content, ("channelId", channel), ("messageId", message));
                await fresh.ExpectAsync("search_messages", "a channel, content intent off", [$"No messages containing '{word}'", Notice], ("channelId", channel), ("searchText", word));
                await fresh.RefusalAsync("search_messages", "server-wide, content intent off", "Discord refuses the server-wide search without the Message Content intent.", ["Discord error 50001", DiscordErrors.SearchIntentNote], ("searchText", word));
                if (mention is not null)
                {
                    await fresh.ExpectAsync("read_messages", "one that mentions the bot, content intent off", [Mentioning, Notice], ("channelId", at.Main), ("messageId", mention));
                }
            });
        }
        finally
        {
            var back = false;
            await SectionAsync(run, "read_messages", "switch the content intent back on", async () =>
            {
                await intent.SetContentAsync(on: true);
                back = await UntilAsync(async () => !await HiddenAsync(channel, message));
            });
            run.Check("read_messages", "others' messages show again, content intent on", back, "They do not: check that the test bot's Message Content intent is on again.");
        }
    }

    /// <summary>
    /// Sends the messages the server-wide search is checked with. It is done early, because Discord takes a while to find a new message.
    /// </summary>
    /// <returns>The messages, or null when one could not be sent, which is in the report.</returns>
    private static async Task<SearchSeeds?> SeedSearchAsync(MessagePlace at)
    {
        var (run, word) = (at.Run, at.Word);
        var channel = await MessageChannelAsync(run, at.Category, "search");
        var restricted = await MessageChannelAsync(run, at.Category, "nsfw", nsfw: true);
        var hook = channel is null ? null : IdIn(await run.CallAsync("save_webhook", "for the search", ("channelId", channel), ("name", MessagesPrefix + "-search")), HookUrl());
        if (channel is null || restricted is null || hook is null)
        {
            return null;
        }

        var ids = new OrderedDictionary<string, string>();
        var (first, second) = (LiveMessages.NewWord(), LiveMessages.NewWord());
        async Task<bool> Seed(string name, string text, params (string, object?)[] parts)
        {
            var id = await SendAsync(run, "to search for: " + name, channel, [("content", $"{word} {text}"), .. parts]);
            return id is not null && ids.TryAdd(name, id);
        }

        async Task SeedFile(string name, string fileName, MemoryStream file)
        {
            using (file)
            {
                ids.Add(name, await PostAsync(at, channel, LiveMessages.WithFile($"{word} {name}", fileName, file)));
            }
        }

        var sent = await Seed("plain", $"{first} one two three four {second}")
            && await Seed("reply", "reply", ("replyToMessageId", ids["plain"]))
            && await Seed("mention", $"<@{at.Bot}>")
            && await Seed("link", "https://example.com/chordly", ("suppressEmbeds", true))
            && await Seed("embed", "embed", ("embed", new { title = "To search for" }))
            && await Seed("picture", LiveMessages.PictureUrl)
            && await Seed("video", "https://www.youtube.com/watch?v=jNQXAC9IVRw")
            && await Seed("gif", "https://giphy.com/gifs/confused-flying-YsTs5ltWtEhnq")
            && await Seed("article", "https://github.com/KineticSoftware/Chordly")
            && await Seed("poll", "poll", ("poll", new { question = "Found?", answers = new[] { "Yes", "No" } }))
            && at.Sticker is not null
            && await Seed("sticker", "sticker", ("stickerIds", at.Sticker));
        var age = await SendAsync(run, "to search for: age-restricted", restricted, ("content", word + " restricted"));
        if (!sent || age is null)
        {
            return null;
        }

        await SeedFile("file", "chordly-notes.txt", new MemoryStream("chordly live test"u8.ToArray()));
        await SeedFile("image", "chordly-photo.png", LiveMessages.Bytes(LiveFiles.Png(64)));
        await SeedFile("sound", "chordly-tune.mp3", LiveMessages.Bytes(LiveFiles.Mp3()));

        // Only this one mentions a role. The tools never do that, so it goes past them.
        var (hookId, token) = WebhookUrl.Parse(hook);
        var pinging = await at.Rest.ExecuteWebhookAsync(hookId.Value, token, LiveMessages.Pinging($"{word} <@&{at.Role}>"), wait: true, cancellationToken: LiveStop.Token);
        ids.Add("webhook", pinging!.Id.ToString(CultureInfo.InvariantCulture));
        run.Check("search_messages", "a message that does mention a role", pinging.MentionedRoleIds.Contains(Number(at.Role)), "Discord did not take the mention, so the search for it has nothing to find.");

        // Not from the main channel: the other checks may be reading it.
        var forward = await LiveForward.PostAsync(run.Bot, channel, channel);
        await run.CallAsync("pin_message", "to search for", ("channelId", channel), ("messageId", ids["plain"]));
        return new SearchSeeds(channel, word, $"{first} {second}", ids, forward, age, restricted);
    }

    /// <summary>
    /// The server-wide search. Most new messages can be found within a minute or two, but in one run Discord still did not find one of them
    /// after three (F-065), and nothing showed when it would. So after two minutes new messages are sent, once.
    /// </summary>
    private static async Task SearchingAsync(MessagePlace at, SearchSeeds seeds)
    {
        if (await at.Run.SettlesAsync("search_messages", "server-wide, the first messages to search for", answer => LiveMessages.Problem(answer, [.. seeds.Ids.Values], []), tries: 41, ("searchText", seeds.Word), ("limit", 100)) is { } missing)
        {
            at.Run.Skip("search_messages", "server-wide, the first messages to search for: Discord had not indexed all of them after two minutes, so new ones were sent. " + missing);
            await RemoveSeedsAsync(at.Run, seeds);
            if (await SeedSearchAsync(at with { Word = LiveMessages.NewWord() }) is not { } others)
            {
                return; // what could not be sent is in the report
            }

            seeds = others;
        }

        await FiltersAsync(at, seeds);
        await RemoveSeedsAsync(at.Run, seeds);
    }

    /// <summary>Deletes the channels the search looked in.</summary>
    private static async Task RemoveSeedsAsync(LiveRun run, SearchSeeds seeds)
    {
        await run.RemoveAsync("delete_channel", "the channel that was searched", ("channelId", seeds.Channel));
        await run.RemoveAsync("delete_channel", "the age-restricted channel", ("channelId", seeds.AgeRestrictedChannel));
    }

    /// <summary>Every filter of the server-wide search: each must find the messages it is for and leave out one it is not for.</summary>
    private static async Task FiltersAsync(MessagePlace at, SearchSeeds seeds)
    {
        var run = at.Run;
        string[] all = [.. seeds.Ids.Values];
        string[] Of(params string[] names) => [.. names.Select(name => seeds.Ids[name])];
        string plain = seeds.Ids["plain"], reply = seeds.Ids["reply"], webhook = seeds.Ids["webhook"];

        // One full answer does not mean that the next one is full: while Discord takes in new messages, the same search is answered now with
        // all of them and now with only some (F-065). So every search goes on for up to a minute, and ends as soon as it is right.
        const int Tries = 21;
        Task<bool> Asks(string step, Func<string, string?> problem, int tries, params (string, object?)[] filters)
            => run.JudgeAsync("search_messages", "server-wide, " + step, problem, tries, filters);
        Task<bool> Finds(string step, string[] wanted, string[] unwanted, params (string, object?)[] filters)
            => Asks(step, answer => LiveMessages.Problem(answer, wanted, unwanted), Tries, [("searchText", seeds.Word), .. filters]);
        Task<bool> Lists(string step, string[] expected, params (string, object?)[] filters)
            => Asks(step, answer => LiveMessages.OrderProblem(answer, expected), Tries, [("searchText", seeds.Word), .. filters]);

        // With nothing in the index, every search below would wait in vain. The index took 31 to 69 seconds in three runs of 2026-12-31 and
        // was not done after 90 in a fourth, so this lasts up to three minutes; it ends as soon as every message is found.
        if (await Asks("every message with a word", answer => LiveMessages.Problem(answer, all, [seeds.AgeRestricted]), 61, ("searchText", seeds.Word), ("limit", 100)))
        {
            await Finds("with age-restricted channels", [plain, seeds.AgeRestricted], [], ("includeNsfw", true), ("limit", 100));
            await Finds("in a named server", [plain], [], ("guildId", Environment.GetEnvironmentVariable("CHORDLY_LIVE_GUILD_ID")), ("limit", 100));
            await Finds("by author", [plain], [webhook], ("authorId", at.Bot));
            await Finds("by author type: bot", [plain], [webhook], ("authorType", "bot"));
            await Finds("by author type: not a bot", [], [plain], ("authorType", "not_bot"));
            await Finds("by author type: webhook", [webhook], [plain], ("authorType", "webhook"));
            await Finds("by author type: not a webhook", [plain], [webhook], ("authorType", "not_webhook"));
            await Finds("by author type: user", [], [plain, webhook], ("authorType", "user"));
            await Finds("by author type: not a user", [plain, webhook], [], ("authorType", "not_user"));
            await Finds("by mentioned user", Of("mention"), [plain], ("mentions", at.Bot));
            await Finds("by mentioned role", [webhook], [plain], ("mentionsRoleId", at.Role));
            await Finds("replies to a user", [reply], [plain], ("repliedToUserId", at.Bot));
            await Finds("replies to a message", [reply], [plain], ("repliedToMessageId", plain));
            await Finds("pinned", [plain], [reply], ("pinned", true));
            await Finds("pinned or not, because Discord ignores false", [plain, reply], [], ("pinned", false));
            await Finds("after a message", Of("mention"), [plain, reply], ("minId", reply));
            await Finds("before a message", [plain], [reply, .. Of("mention")], ("maxId", reply));
            await Finds("by linked host", Of("link"), [plain, .. Of("picture")], ("linkHostname", "example.com"));
            await Finds("by file type", Of("file", "image"), [plain, .. Of("sound")], ("attachmentExtension", "txt,png"));
            await Finds("by file name", Of("file"), [plain, .. Of("image")], ("attachmentFilename", "chordly-notes.txt"));

            string[] things = ["link", "embed", "file", "image", "video", "sound", "sticker", "poll"];
            foreach (var thing in things)
            {
                await Finds("that have: " + thing, Of(thing), [plain], ("has", thing));
            }

            await Finds("that have none of those", [plain], Of(things), ("has", string.Join(',', things.Select(thing => "not_" + thing))));

            // A forward has no text of its own, so this is also a search with filters alone.
            await Asks("that have: snapshot, with no text", answer => LiveMessages.Problem(answer, [seeds.Forward], [reply]), Tries, ("has", "snapshot"), ("minId", plain));

            // The channel of many pins is still being filled, so this one ends at the forward and starts with the oldest.
            var afterForward = (Number(seeds.Forward) + 1).ToString(CultureInfo.InvariantCulture);
            await Asks("that do not have: snapshot, with no text", answer => LiveMessages.Problem(answer, [reply], [seeds.Forward]), Tries, ("has", "not_snapshot"), ("minId", plain), ("maxId", afterForward), ("sortOrder", "asc"), ("limit", 100));
            await LinkEmbedsAsync(at, seeds, Finds);
            await Finds("by embed type: sound", [], [plain, .. Of("video", "sound")], ("embedType", "sound"));

            await Lists("oldest first", [.. all.Take(3)], ("sortBy", "timestamp"), ("sortOrder", "asc"), ("limit", 3));
            await Lists("oldest first, without the first", [.. all.Skip(1).Take(2)], ("sortOrder", "asc"), ("offset", 1), ("limit", 2));
            await Lists("newest first", [all[^1], all[^2]], ("sortOrder", "desc"), ("limit", 2));
            await Finds("by relevance", all, [], ("sortBy", "relevance"), ("limit", 100));
            await Asks("how many there are in all", answer => answer.Contains(LiveMessages.TwoOfMore, StringComparison.Ordinal) ? null : "The answer does not say that there are more.", Tries, ("searchText", seeds.Word), ("limit", 2));
            await Asks("words that are far apart", answer => LiveMessages.Problem(answer, [plain], []), Tries, ("searchText", seeds.Near), ("slop", 10));
            await Asks("words that must be together", answer => LiveMessages.Problem(answer, [], [plain]), Tries, ("searchText", seeds.Near), ("slop", 0));
        }
    }

    /// <summary>The searches by what Discord makes of a link. What it makes of it is checked first, so that a failure says which it was.</summary>
    private static async Task LinkEmbedsAsync(MessagePlace at, SearchSeeds seeds, Func<string, string[], string[], (string, object?)[], Task<bool>> finds)
    {
        string[] plain = [seeds.Ids["plain"]];
        foreach (var (name, word, type) in new[] { ("picture", "image", EmbedType.Image), ("video", "video", EmbedType.Video), ("gif", "gif", EmbedType.Gifv), ("article", "article", EmbedType.Article) })
        {
            var made = "none";
            var asMeant = await UntilAsync(async () =>
            {
                var embeds = (await MessageAsync(at, seeds.Channel, seeds.Ids[name])).Embeds;
                made = embeds.Count == 0 ? "none" : string.Join(", ", embeds.Select(embed => embed.Type));
                return embeds.Any(embed => embed.Type == type);
            });
            if (!asMeant)
            {
                at.Run.Fail("search_messages", "server-wide, by embed type: " + word, $"There is nothing to find: Discord made this embed of the {name} link: {made}.");
                continue;
            }

            await finds("by embed type: " + word, [seeds.Ids[name]], plain, [("embedType", word)]);
            if (type == EmbedType.Video)
            {
                await finds("by embed provider", [seeds.Ids[name]], [.. plain, seeds.Ids["article"]], [("embedProvider", "YouTube")]);
            }
        }
    }

    /// <summary>Fills a channel with messages and pins all but the last. The first one has the run's word.</summary>
    /// <returns>ID of the last message, or what went wrong.</returns>
    private static async Task<(string? Last, string Problem)> FillAsync(MessagePlace at, string channel)
    {
        try
        {
            for (var i = 1; i < ManyPins; i++)
            {
                var message = await PostAsync(at, channel, new MessageProperties { Content = i == 1 ? "the first: " + at.Word + "first" : $"message {i}" });
                await at.Rest.PinMessageAsync(Number(channel), Number(message), cancellationToken: LiveStop.Token);
            }

            return (await PostAsync(at, channel, new MessageProperties { Content = "the last" }), string.Empty);
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            return (null, e.Message);
        }
    }

    /// <summary>A channel with more pins than fit in one of Discord's answers, and more messages: each pin adds a notice.</summary>
    private static async Task ManyAsync(MessagePlace at, string channel, Task<(string? Last, string Problem)> filling)
    {
        var run = at.Run;
        var (last, problem) = await filling;
        if (last is null)
        {
            run.Fail("pin_message", "fill a channel with pins", problem);
            return;
        }

        await run.CallAsync("pin_message", "a message, with 50 pinned already", ("channelId", channel), ("messageId", last));
        await run.ExpectAsync("read_messages", "more than 50 pinned messages", [LiveMessages.Pinned(ManyPins)], ("channelId", channel), ("pinned", true));
        await run.JudgeAsync("read_messages", "the two latest pinned messages", answer => LiveMessages.Ids(answer) is { Length: 2 } ids && ids[0] == last ? null : "It lists others.", tries: 1, ("channelId", channel), ("pinned", true), ("count", 2));

        var word = at.Word + "first";
        await run.ExpectAsync("search_messages", "a channel's latest 100 messages", [LiveMessages.NoMatch(word, 100)], ("channelId", channel), ("searchText", word), ("limit", 100));
        await run.ExpectAsync("search_messages", "a channel, past its latest 100 messages", [LiveMessages.OneMatch], ("channelId", channel), ("searchText", word));
        await run.RemoveAsync("delete_channel", "the channel with many pins", ("channelId", channel));
    }
}
