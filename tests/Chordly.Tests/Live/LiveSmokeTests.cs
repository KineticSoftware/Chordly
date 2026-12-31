using System.Globalization;
using System.Text.RegularExpressions;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The opt-in live run (R-103): every tool against a real server set aside for testing. It makes its own channels, roles and the
/// rest under one name prefix and removes them again, and it changes the server's own settings and puts them back. What cannot be
/// undone runs in preview mode, where nothing is sent. It switches the test bot's own Server Members and Message Content intents
/// off for a few calls, and back on. It is skipped unless <c>CHORDLY_LIVE_GUILD_ID</c> names the server.
/// </summary>
public partial class LiveSmokeTests
{
    private const string Prefix = "chordly-live";

    /// <summary>An ID that belongs to nothing, for calls that are only previewed.</summary>
    private const string NoSuchId = "100000000000000001";

    /// <summary>What the run sends, and then looks for in what it reads back.</summary>
    internal const string SentText = "chordly live test", EditedText = "chordly live test, edited", SentTitle = "Live test", SentDescription = "An embed";

    /// <summary>What a read shows for the one reaction the run adds.</summary>
    internal const string SentReaction = "Reactions: 👍 1";

    /// <summary>What a read shows for the start of the embed the run sends.</summary>
    internal const string SentEmbed = "Embed: `" + SentTitle + "`";

    [Fact]
    public async Task Every_tool_against_a_real_scratch_server()
    {
        var guild = Environment.GetEnvironmentVariable("CHORDLY_LIVE_GUILD_ID");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(guild), "Set CHORDLY_LIVE_GUILD_ID to a server set aside for testing, and CHORDLY_DISCORD_TOKEN_FILE, to run this.");

        var bots = LiveBotPool.Read(Environment.GetEnvironmentVariable);
        var start = LiveBotPool.Start(Environment.GetEnvironmentVariable, bots.Count);
        var choice = await LiveBotPool.ChooseAsync(bots, start, guild, Prefix + "-limits", _ => new LiveLimits(new RestRequestHandler()));
        await using var run = await LiveRun.StartAsync(guild, choice.Bot);
        run.Times.Section("Before the steps");
        var bot = await RequireTestBotAsync(run, guild); // before the first tool that changes anything, the sweep included
        using var intent = LiveIntent.For(run.Bot);
        using var limits = new LiveLimits(new RestRequestHandler());
        using var rest = run.Bot.CreateClient(limits);
        await intent.SetAsync(on: true); // a run that was killed may have left either off
        await intent.SetContentAsync(on: true);
        await SweepAsync(run);
        try
        {
            RequireRoles(run, choice);

            // First what switches an intent of the bot, or counts or orders what the whole server has. The bot is seen to come
            // online beside it, because after another connection Discord can still count the bot as online.
            await run.SideBySideAsync(
                ("Channels and roles, the basics", lane => ChannelsAndRolesAsync(lane, intent, bot)),
                ("Shown online", ShownOnlineAsync));
            run.Times.Section("Server, what is counted");
            var scene = new ServerScene(run, rest, bot, ulong.Parse(guild, CultureInfo.InvariantCulture), Download: true, limits);
            var things = await CoverServerFirstAsync(scene);

            // Then what does not disturb each other. Each part has channels and roles of its own.
            ServerLog log = default;
            MessagesLeft? messages = null;
            await run.SideBySideAsync(
                ("Reading everything", lane => ReadingPartAsync(lane, bot)),
                ("Channels", lane => ChannelsPartAsync(lane, bot)),
                ("Members", lane => CoverMembersAsync(lane, bot)),
                ("Messages", async lane => messages = await CoverMessagesAsync(lane, rest, bot)),
                ("Server", async lane => log = await CoverServerBesideAsync(scene with { Run = lane }, things)),
                ("Community", lane => CoverCommunityAsync(lane, bot)));

            // Last what the other steps would disturb, or that would disturb them: no channel or role may change while a template is
            // compared with the server, nobody can join while invites are paused, and an intent is off for everything the bot does.
            await run.SideBySideAsync(
                ("Templates and pauses", lane => TemplatesPartAsync(scene with { Run = lane }, things)),
                ("Message Content intent", lane => messages?.News is { } news ? ContentIntentAsync(messages.At with { Run = lane }, news) : Task.CompletedTask));
            run.Times.Section("Doctor");
            await AttemptAsync(run, "--doctor", "with and without an intent", () => DoctorAsync(run));
            run.Times.Section("What the parts left for last");
            await CoverServerLastAsync(scene, things, log);
            if (messages is not null)
            {
                await RemoveMessagesAsync(messages with { At = messages.At with { Run = run } });
            }

            await run.CheckParametersAsync();
        }
        finally
        {
            try
            {
                run.Times.Section("Tidying up");
                await LiveStop.PutBackAsync(() => SweepAsync(run));
            }
            finally
            {
                var report = run.Report();
                if (Environment.GetEnvironmentVariable("CHORDLY_LIVE_REPORT") is { Length: > 0 } path)
                {
                    await File.WriteAllTextAsync(path, report, CancellationToken.None);
                }

                if (Environment.GetEnvironmentVariable("CHORDLY_LIVE_TIMES") is { Length: > 0 } times)
                {
                    await File.WriteAllTextAsync(times, choice.Report() + "\n\n" + run.Times.Report(), CancellationToken.None);
                }

                TestContext.Current.TestOutputHelper?.WriteLine(choice.Report() + "\n\n" + report);
            }
        }

        var tried = run.Steps.Select(step => step.Tool).ToHashSet(StringComparer.Ordinal);
        var missed = (await run.ToolNamesAsync()).Where(tool => !tried.Contains(tool));
        Assert.Equal(string.Empty, string.Join(", ", missed));
        Assert.Empty(await LeftAsync(run));
        Assert.DoesNotContain(run.Steps, LiveRun.Fails);
    }

    /// <summary>
    /// Goes by how many roles Discord still lets the chosen bot make and edit. With too few new ones the run ends here: most parts need
    /// a role, and each would wait for it in vain. With too few edits only the steps that make them are left out.
    /// </summary>
    /// <param name="run">The run, whose report also names the bots that were passed over.</param>
    /// <param name="choice">The bot that was chosen.</param>
    internal static void RequireRoles(LiveRun run, LiveBotChoice choice)
    {
        foreach (var passed in choice.PassedOver)
        {
            run.Skip(passed.Bot.ToString(), passed.Why ?? string.Empty);
        }

        if (choice.NoRun is { } none)
        {
            run.Fail("save_role", "how many roles Discord lets the bot make", choice.Answer.Why ?? none);
            Assert.Fail(none);
        }

        if (choice.Answer.Problem is { } unknown)
        {
            // One failed request is no reason to try nothing.
            run.Fail("save_role", "how many roles Discord lets the bot make and edit", unknown);
        }
        else if (choice.Answer.Left?.NoEdits is { } few)
        {
            run.LeaveOutRoleEdits(few);
        }
    }

    /// <summary>What mostly reads, and the first steps on expressions and events.</summary>
    private static async Task ReadingPartAsync(LiveRun run, string bot)
    {
        await ReadEverythingAsync(run, bot);
        run.Times.Section("Fixtures");
        await CoverFixturesAsync(run, bot);
        run.Times.Section("Expressions");
        await ExpressionsAsync(run);
        run.Times.Section("Events");
        await EventsAsync(run);
        run.Times.Section("What is only previewed");
        await DangerousAsync(run, bot);
    }

    /// <summary>The channels, and then what changes the bot's nickname, one after the other.</summary>
    private static async Task ChannelsPartAsync(LiveRun run, string bot)
    {
        await CoverChannelsAsync(run, bot);
        run.Times.Section("Guards");
        await CoverGuardsAsync(run, bot);
        run.Times.Section("The bot's profile");
        await CoverIdentityAsync(run, bot);
    }

    /// <summary>The server's template, of which it can have one, the pauses, and the first steps on auto moderation, one after the other.</summary>
    private static async Task TemplatesPartAsync(ServerScene scene, ServerThings things)
    {
        await CoverServerAloneAsync(scene, things);
        await ModerationRulesAndTemplatesAsync(scene.Run);
    }

    private static string? IdIn(string? text, Regex pattern)
        => text is not null && pattern.Match(text) is { Success: true } match ? match.Groups[1].Value : null;

    private static string? IdIn(string? text) => IdIn(text, AnyId());

    /// <summary>
    /// Stops the run unless the bot is in the test server and no other. The run removes and makes things that belong to the bot
    /// wherever it is, such as its application emoji, so a bot that also serves a real server must not be used.
    /// </summary>
    /// <returns>ID of the bot.</returns>
    private static async Task<string> RequireTestBotAsync(LiveRun run, string guild)
    {
        var servers = await run.EveryServerAsync();
        Assert.True(
            OnlyInServer(servers, guild),
            "Nothing was changed. The live test needs a bot that is in the test server and no other. Asked which servers it is in, the bot answered:\n" + ServersToShow(servers, Environment.GetEnvironmentVariable("GITHUB_ACTIONS")));
        return IdIn(servers, BotId()) ?? IdIn(servers) ?? NoSuchId;
    }

    /// <summary>
    /// What the refusal says about the bot's servers. A run in GitHub Actions has a public log, so there only the line with their
    /// number is kept, and none of their names or IDs.
    /// </summary>
    /// <param name="identity">The answer of get_bot_identity with the servers included.</param>
    /// <param name="githubActions">The GITHUB_ACTIONS variable, which is "true" in a run whose log anyone can read.</param>
    /// <returns>The whole answer, or the line that counts the servers.</returns>
    internal static string ServersToShow(string identity, string? githubActions)
        => githubActions != "true" ? identity
            : ServerCount().Match(identity) is { Success: true } count ? count.Value + " (names and IDs are left out of a public log)"
            : "no server list (the answer is left out of a public log)";

    /// <summary>Whether the bot's server list holds the one server and nothing else.</summary>
    /// <param name="identity">The answer of get_bot_identity with the servers included, from a process with no server allow-list.</param>
    /// <param name="guild">ID of the server.</param>
    /// <returns>True when the answer ends with a list of that server alone.</returns>
    internal static bool OnlyInServer(string identity, string guild)
        => Regex.IsMatch(identity, $@"\n\nServers \(1\):\n- [^\n]* \(ID: {Regex.Escape(guild)}\)( \[owner\])?\z");

    private static async Task ReadEverythingAsync(LiveRun run, string bot)
    {
        // Templates come later: Discord shows them only to a bot that sees every channel, and other steps hide one meanwhile.
        string[] sections = ["preview", "vanity_url", "widget", "welcome_screen", "new_member_welcome", "onboarding", "join_requests", "integrations", "voice_regions", "prune_estimate"];
        await run.CallAsync("get_server", "summary");
        foreach (var section in sections)
        {
            await run.TryAsync("get_server", section, ("include", section));
        }

        await run.CallAsync("get_bot_identity", "with servers and application", ("include", "servers,application"));
        await run.CallAsync("list_channels", "all");
        await run.CallAsync("list_roles", "all");
        await run.CallAsync("list_threads", "active");
        await run.CallAsync("get_members", "a page", ("limit", 5));
        await run.CallAsync("get_members", "one, with voice state", ("userId", bot), ("includeVoiceState", true));
        await run.CallAsync("get_permissions", "of the bot", ("memberId", bot));
        await run.CallAsync("get_audit_log", "latest", ("limit", 5));
        await run.CallAsync("get_bans", "list", ("limit", 5));
        await run.CallAsync("get_invites", "all", ("withCounts", true));
        await run.CallAsync("get_webhooks", "of the server");
        await run.CallAsync("get_events", "all", ("withUserCount", true));
        await run.CallAsync("get_automod_rules", "all");
        foreach (var kind in (string[])["emoji", "sticker", "sound"])
        {
            await run.CallAsync("get_expressions", kind, ("kind", kind));
        }

        await run.CallAsync("get_expressions", "application emoji", ("scope", "application"));
        await run.CallAsync("get_expressions", "standard stickers", ("kind", "sticker"), ("scope", "standard"));
        foreach (var what in (string[])["skus", "entitlements"])
        {
            await run.TryAsync("get_monetization", what, ("what", what));
        }

        await run.TryAsync("search_messages", "by text", ("searchText", "chordly"), ("limit", 5));
    }

    private static async Task ChannelsAndRolesAsync(LiveRun run, LiveIntent intent, string bot)
    {
        var category = IdIn(await run.CallAsync("save_channel", "new category", ("name", Prefix + "-category"), ("type", "category")));
        var text = IdIn(await run.CallAsync("save_channel", "new text channel", ("name", Prefix + "-text"), ("type", "text"), ("categoryId", category)));
        await run.TryAsync("save_channel", "new voice channel", ("name", Prefix + "-voice"), ("type", "voice"), ("categoryId", category));
        var forum = IdIn(await run.TryAsync("save_channel", "new forum", ("name", Prefix + "-forum"), ("type", "forum"), ("categoryId", category)));
        var stage = IdIn(await run.TryAsync("save_channel", "new stage", ("name", Prefix + "-stage"), ("type", "stage"), ("categoryId", category)));
        var announcements = IdIn(await run.TryAsync("save_channel", "new announcement channel", ("name", Prefix + "-news"), ("type", "announcement"), ("categoryId", category)));

        var role = IdIn(await run.CallAsync("save_role", "new role", ("name", Prefix + "-role"), ("color", 0x5865F2), ("permissionNames", "VIEW_CHANNEL,SEND_MESSAGES")));
        if (role is null)
        {
            run.Skip("set_channel_permissions", "no test role was made");
            run.Skip("remove_channel_permissions", "no test role was made");
            run.Skip("delete_role", "no test role was made");
            run.Skip("reorder_roles", "no test role was made");
        }
        else
        {
            if (!run.SkipsRoleEdit("save_role", "an edit of the test role"))
            {
                await run.CallAsync("save_role", "edit", ("roleId", role), ("name", Prefix + "-role-edited"), ("hoist", true));
            }

            await run.CallAsync("reorder_roles", "to the bottom", ("moves", new[] { new { roleId = role, position = 1 } }));
            await run.CallAsync("get_permissions", "of the new role", ("roleId", role));
            await run.CallAsync("get_members", "of the new role", ("roleId", role));

            // With nobody holding it the call above reads no member back, so the bot takes the role and is looked for from just
            // before its own ID.
            if (await run.CallAsync("edit_member", "give the bot the test role", ("userId", bot), ("addRoleIds", role)) is null)
            {
                run.Skip("get_members", "the bot could not be given the test role, so no member of it was looked for");
            }
            else
            {
                var before = (ulong.Parse(bot, CultureInfo.InvariantCulture) - 1).ToString(CultureInfo.InvariantCulture);
                await run.ExpectAsync("get_members", "of the role, from after an ID", [$"(ID: {bot})"], ("roleId", role), ("after", before), ("limit", 1));
                await run.CallAsync("edit_member", "take the test role back", ("userId", bot), ("removeRoleIds", role));
            }
        }

        var nickname = IdIn(await run.QuietAsync("get_members", ("userId", bot)), Nickname()) is { } old && old != "none"
            && !old.StartsWith(Prefix, StringComparison.Ordinal) ? old : string.Empty; // a run that was killed may have left one of its own
        try
        {
            await run.TryAsync("edit_member", "the bot's own nickname", ("userId", bot), ("nickname", Prefix));
            await run.TryAsync("edit_member", "put it back", ("userId", bot), ("nickname", nickname));
            await run.TryAsync("edit_bot_identity", "nickname", ("nickname", Prefix + "-bot"));
        }
        finally
        {
            await LiveStop.PutBackAsync(() => run.TryAsync("edit_bot_identity", "put it back", ("nickname", nickname)));
        }

        if (text is null)
        {
            run.Skip("send_message", "no test channel");
            return;
        }

        await run.CallAsync("get_channel", "the test channel", ("channelId", text));
        await run.CallAsync("save_channel", "edit topic", ("channelId", text), ("topic", "Made by the live test"));
        await run.CallAsync("reorder_channels", "within the test category", ("moves", new[] { new { channelId = text, position = 0 } }));
        if (role is not null)
        {
            await run.CallAsync("set_channel_permissions", "for the test role", ("channelId", text), ("targetType", "role"), ("targetId", role), ("allowPermissions", "VIEW_CHANNEL"), ("denyPermissions", "SEND_MESSAGES"));
            await run.CallAsync("get_permissions", "of the role in the channel", ("roleId", role), ("channelId", text));
            await run.CallAsync("remove_channel_permissions", "for the test role", ("channelId", text), ("targetType", "role"), ("targetId", role));
        }

        await MessagesAsync(run, text);
        await ForwardedAsync(run, text, category);
        await ThreadsAsync(run, text, forum, bot);
        await MembersIntentAsync(run, intent, text, role, bot);
        await InvitesAndWebhooksAsync(run, text, bot);
        await StageAndNewsAsync(run, text, stage, announcements);

        if (role is not null)
        {
            await run.RemoveAsync("delete_role", "the test role", ("roleId", role));
        }

        await run.RemoveAsync("delete_channel", "the test channel", ("channelId", text));
    }

    private static async Task MessagesAsync(LiveRun run, string channel)
    {
        var sent = IdIn(await run.CallAsync("send_message", "text", ("channelId", channel), ("content", SentText)), MessageId());
        var embedded = await run.CallAsync("send_message", "embed", ("channelId", channel), ("embed", new { title = SentTitle, description = SentDescription })) is not null;
        var poll = IdIn(await run.TryAsync("send_message", "poll", ("channelId", channel), ("poll", new { question = "Does it work?", answers = new[] { "Yes", "No" } })), MessageId());
        if (poll is not null)
        {
            await run.CallAsync("get_poll_voters", "of answer 1", ("channelId", channel), ("messageId", poll), ("answerId", 1));
            await run.CallAsync("end_poll", "the test poll", ("channelId", channel), ("messageId", poll));
        }

        if (sent is null)
        {
            return;
        }

        await run.CallAsync("send_message", "reply", ("channelId", channel), ("content", "a reply"), ("replyToMessageId", sent));
        // A read is held to what was done: a bot that may not react or pin reads back no reaction or pin, and the step before says so.
        var reacted = await run.CallAsync("add_reaction", "thumbs up", ("channelId", channel), ("messageId", sent), ("emoji", "👍")) is not null;
        await run.CallAsync("get_reactions", "thumbs up", ("channelId", channel), ("messageId", sent), ("emoji", "👍"));
        await run.ExpectAsync("read_messages", "one, with its reaction", reacted ? [SentText, SentReaction] : [SentText], ("channelId", channel), ("messageId", sent));
        await run.CallAsync("remove_reaction", "own", ("channelId", channel), ("messageId", sent), ("emoji", "👍"));
        var pinned = await run.CallAsync("pin_message", "pin", ("channelId", channel), ("messageId", sent)) is not null;
        await run.ExpectAsync("read_messages", "latest", embedded ? [SentText, SentEmbed, SentDescription] : [SentText], ("channelId", channel), ("count", 10));
        await run.ExpectAsync("read_messages", "pinned", pinned ? [SentText] : [], ("channelId", channel), ("pinned", true));
        await run.CallAsync("pin_message", "unpin", ("channelId", channel), ("messageId", sent), ("pinned", false));
        var edited = await run.CallAsync("edit_message", "own", ("channelId", channel), ("messageId", sent), ("content", EditedText)) is not null;
        await run.ExpectAsync("read_messages", "the edited one", edited ? [EditedText] : [], ("channelId", channel), ("messageId", sent));
        await run.RemoveAsync("delete_message", "own", ("channelId", channel), ("messageId", sent));
    }

    /// <summary>
    /// A forward into a channel of its own, so that a search of that channel can only find the text in what was forwarded. Both reads
    /// are made: a list is written from Discord's JSON, and one message from its objects.
    /// </summary>
    private static async Task ForwardedAsync(LiveRun run, string source, string? category)
    {
        var target = IdIn(await run.CallAsync("save_channel", "a channel to forward to", ("name", Prefix + "-forwards"), ("type", "text"), ("categoryId", category)));
        if (target is null)
        {
            run.Skip("read_messages", "no channel to forward to, so no forwarded message was read");
            return;
        }

        string forward;
        try
        {
            forward = await LiveForward.PostAsync(run.Bot, source, target);
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            // Kept as one failed line, so that the rest of the run still happens. The sweep removes the channel.
            run.Fail("read_messages", "post a message and forward it", e.Message);
            return;
        }
        await run.ExpectAsync("read_messages", "a list with a forwarded message", LiveForward.Shown, ("channelId", target), ("count", 5));
        await run.ExpectAsync("read_messages", "one forwarded message", LiveForward.Shown, ("channelId", target), ("messageId", forward));
        await run.ExpectAsync("search_messages", "for forwarded text", ["Found 1 matching", LiveForward.Text], ("channelId", target), ("searchText", LiveForward.Text));
        await run.RemoveAsync("delete_channel", "the channel forwarded to", ("channelId", target));
    }

    private static async Task ThreadsAsync(LiveRun run, string channel, string? forum, string bot)
    {
        var thread = IdIn(await run.CallAsync("create_thread", "in a text channel", ("channelId", channel), ("name", Prefix + "-thread")));
        if (thread is not null)
        {
            await run.CallAsync("send_message", "into the thread", ("channelId", thread), ("content", "in the thread"));
            await run.CallAsync("add_thread_member", "the bot", ("threadId", thread), ("userId", bot));
            await run.CallAsync("list_threads", "with the new thread", ("channelId", channel));
            await run.CallAsync("remove_thread_member", "the bot", ("threadId", thread), ("userId", bot));
            await run.TryAsync("save_channel", "archive the thread", ("channelId", thread), ("archived", true));
            await run.RemoveAsync("delete_channel", "the thread", ("channelId", thread));
        }

        if (forum is not null)
        {
            await run.CallAsync("create_thread", "forum post", ("channelId", forum), ("name", Prefix + "-post"), ("content", "a post"));
            await run.TryAsync("list_threads", "search the forum", ("channelId", forum), ("search", "post"));
        }
    }

    /// <summary>What Chordly says it can and cannot read about members with and without the Server Members intent.</summary>
    private static async Task MembersIntentAsync(LiveRun run, LiveIntent intent, string channel, string? role, string bot)
    {
        var thread = IdIn(await run.CallAsync("create_thread", "for the intent checks", ("channelId", channel), ("name", Prefix + "-intent")));
        if (thread is null)
        {
            return; // the failed call is in the report
        }

        await run.CallAsync("add_thread_member", "the bot, for the intent checks", ("threadId", thread), ("userId", bot));
        await run.ExpectAsync("get_channel", "a thread's members, intent on", [$"Thread members (1): {bot}"], ("channelId", thread));
        var name = await intent.BotNameAsync();

        var listsAgain = false;

        const string Off = "with the Server Members intent off, Discord refuses this and the tool says which intent it needs.";
        string[] refused = ["Discord error 50001", "Server Members intent"];
        try
        {
            await run.Turns.TakeAsync(LiveTurns.Connection, () => intent.SetAsync(on: false));
            await UntilAsync(async () => (await run.QuietAsync("get_members", ("limit", 1))).Contains("Server Members intent", StringComparison.Ordinal));
            await run.RefusalAsync("get_members", "a page, intent off", Off, refused, ("limit", 5));
            if (role is not null)
            {
                // With after, the role's members are looked for in the list even when its count says nobody has it.
                await run.RefusalAsync("get_members", "of a role, intent off", Off, refused, ("roleId", role), ("after", NoSuchId));
            }

            await run.ExpectAsync("get_members", "search by name, intent off", [$"(ID: {bot})"], ("query", name[..^1])); // a prefix, not the whole name
            await run.ExpectAsync("get_channel", "a thread's members, intent off", ["Listing them needs the Server Members intent."], ("channelId", thread));
        }
        finally
        {
            await intent.SetAsync(on: true);
            listsAgain = await UntilAsync(async () => !(await run.QuietAsync("get_members", ("limit", 1))).Contains("Server Members intent", StringComparison.Ordinal));
        }

        run.Check("get_members", "the intent is on again", listsAgain, "Members still cannot be listed: check that the test bot's Server Members intent is on again.");
        await run.RemoveAsync("delete_channel", "the intent thread", ("channelId", thread));
    }

    /// <summary>Waits a while for a change to take effect.</summary>
    /// <param name="done">Whether it has.</param>
    /// <param name="every">The time between two looks, or null to look often at first.</param>
    /// <returns>Whether it did.</returns>
    private static async Task<bool> UntilAsync(Func<Task<bool>> done, TimeSpan? every = null)
    {
        LivePatience patience = new(15, TimeSpan.FromSeconds(2), every);
        do
        {
            if (await done())
            {
                return true;
            }
        }
        while (await patience.WaitAsync());

        return false;
    }

    private static async Task InvitesAndWebhooksAsync(LiveRun run, string channel, string bot)
    {
        var code = IdIn(await run.CallAsync("create_invite", "one use, ten minutes", ("channelId", channel), ("maxAge", 600), ("maxUses", 1), ("unique", true)), InviteCode());
        if (code is not null)
        {
            await run.CallAsync("get_invites", "one", ("inviteCode", code), ("withCounts", true));
            await run.TryAsync("edit_invite_targets", "name the bot", ("inviteCode", code), ("addUserIds", bot));
            await run.ExpectHiddenAsync("get_invites", "one, with who it is for", new([("the bot", bot)]), ("inviteCode", code), ("withTargetUsers", true));
            await run.RemoveAsync("delete_invite", "the test invite", ("inviteCode", code));
        }
        else
        {
            run.Skip("delete_invite", "no invite was made");
        }

        var created = await run.CallAsync("save_webhook", "new", ("channelId", channel), ("name", Prefix + "-hook"));
        var url = IdIn(created, HookUrl());
        var hook = IdIn(created);
        if (url is null || hook is null)
        {
            run.Skip("send_webhook_message", "no webhook was made");
            run.Skip("delete_webhook", "no webhook was made");
            return;
        }

        await run.CallAsync("get_webhooks", "of the channel", ("channelId", channel));
        await run.CallAsync("save_webhook", "rename", ("webhookId", hook), ("name", Prefix + "-hook-edited"));
        var posted = IdIn(await run.CallAsync("send_webhook_message", "text", ("webhookUrl", url), ("message", "from the webhook")), MessageId());
        if (posted is not null)
        {
            await run.TryAsync("read_messages", "a webhook's own message", ("webhookUrl", url), ("messageId", posted));
            await run.TryAsync("edit_message", "a webhook's own message", ("webhookUrl", url), ("messageId", posted), ("content", "edited"));
            await run.TryAsync("delete_message", "a webhook's own message", ("webhookUrl", url), ("messageId", posted));
        }

        await run.RemoveAsync("delete_webhook", "the test webhook", ("webhookId", hook));
    }

    private static async Task StageAndNewsAsync(LiveRun run, string channel, string? stage, string? announcements)
    {
        if (stage is not null)
        {
            await run.TryAsync("set_stage_instance", "go live", ("channelId", stage), ("topic", "Live test"));
            await run.TryAsync("end_stage_instance", "end it", ("channelId", stage));
            await run.PreviewAsync("edit_voice_state", "the bot on stage", ("channelId", stage), ("suppress", false));
        }
        else
        {
            run.Skip("set_stage_instance", "the server cannot have a stage channel");
            run.Skip("end_stage_instance", "the server cannot have a stage channel");
            await run.PreviewAsync("edit_voice_state", "no stage channel", ("channelId", channel), ("suppress", false));
        }

        if (announcements is not null)
        {
            var post = IdIn(await run.CallAsync("send_message", "announcement", ("channelId", announcements), ("content", "news")), MessageId());
            if (post is not null)
            {
                await run.CallAsync("publish_message", "the announcement", ("channelId", announcements), ("messageId", post));
            }

            await run.TryAsync("follow_announcement_channel", "into the test channel", ("channelId", announcements), ("targetChannelId", channel));
        }
        else
        {
            run.Skip("publish_message", "only a community server has announcement channels");
            run.Skip("follow_announcement_channel", "only a community server has announcement channels");
        }
    }

    private static async Task ExpressionsAsync(LiveRun run)
    {
        foreach (var (kind, scope, image) in new[]
        {
            ("emoji", "server", LiveFiles.Png(64)),
            ("emoji", "application", LiveFiles.Png(64)),
            ("sticker", "server", LiveFiles.Png(320)),
            ("sound", "server", LiveFiles.Mp3()),
        })
        {
            var label = $"{scope} {kind}";
            var id = IdIn(await run.TryAsync("save_expression", "new " + label, ("kind", kind), ("scope", scope), ("name", "chordly_live"), ("image", image), ("tags", kind == "sticker" ? "test" : null)));
            if (id is null)
            {
                run.Skip("delete_expression", $"no {label} was made");
                continue;
            }

            await run.CallAsync("get_expressions", "the new " + label, ("kind", kind), ("scope", scope), ("id", id));
            await run.TryAsync("save_expression", "rename " + label, ("kind", kind), ("scope", scope), ("id", id), ("name", "chordly_live_2"));
            await run.RemoveAsync("delete_expression", label, ("kind", kind), ("scope", scope), ("id", id));
        }
    }

    private static async Task EventsAsync(LiveRun run)
    {
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var created = await run.CallAsync(
            "save_event",
            "new, outside Discord",
            ("name", Prefix + "-event"),
            ("entityType", "external"),
            ("location", "Nowhere"),
            ("scheduledStartTime", start.ToString("o", CultureInfo.InvariantCulture)),
            ("scheduledEndTime", start.AddHours(1).ToString("o", CultureInfo.InvariantCulture)));
        if (IdIn(created) is not { } id)
        {
            run.Skip("delete_event", "no event was made");
            run.Skip("save_event_exception", "no event was made");
            run.Skip("delete_event_exception", "no event was made");
            return;
        }

        await run.CallAsync("get_events", "one", ("eventId", id));
        await run.CallAsync("get_events", "its users", ("eventId", id), ("users", true));
        await run.CallAsync("save_event", "edit", ("eventId", id), ("description", "Made by the live test"));
        await run.TryAsync("save_event", "repeat weekly", ("eventId", id), ("repeats", "weekly"));
        var exception = IdIn(await run.TryAsync("save_event_exception", "cancel the second", ("eventId", id), ("originalStartTime", start.AddDays(7).ToString("o", CultureInfo.InvariantCulture)), ("canceled", true)), ExceptionId());
        if (exception is not null)
        {
            await run.CallAsync("delete_event_exception", "undo it", ("eventId", id), ("exceptionId", exception));
        }
        else
        {
            run.Skip("delete_event_exception", "no exception was made");
        }

        await run.RemoveAsync("delete_event", "the test event", ("eventId", id));
    }

    private static async Task ModerationRulesAndTemplatesAsync(LiveRun run)
    {
        var rule = IdIn(await run.TryAsync("save_automod_rule", "new keyword rule", ("name", Prefix + "-rule"), ("triggerType", "keyword"), ("keywords", new[] { "chordlylivenonsense" }), ("blockMessage", true), ("enabled", false)));
        if (rule is not null)
        {
            await run.CallAsync("get_automod_rules", "one", ("ruleId", rule));
            await run.CallAsync("save_automod_rule", "rename", ("ruleId", rule), ("name", Prefix + "-rule-edited"));
            await run.RemoveAsync("delete_automod_rule", "the test rule", ("ruleId", rule));
        }
        else
        {
            run.Skip("delete_automod_rule", "no rule was made");
        }

        // A server has one template at most, so an existing one is left exactly as it is.
        var existing = await run.QuietAsync("get_server", ("include", "templates"));
        if (ListedTemplate().IsMatch(existing))
        {
            await run.PreviewAsync("save_template", "the server already has one", ("name", Prefix), ("description", "live test"));
            await run.PreviewAsync("delete_template", "the server already has one", ("code", NoSuchId));
            return;
        }

        var code = IdIn(await run.TryAsync("save_template", "new", ("name", Prefix + "-template"), ("description", "live test")), TemplateCode());
        if (code is null)
        {
            run.Skip("delete_template", "no template was made");
            return;
        }

        await run.TryAsync("save_template", "rename and sync", ("code", code), ("name", Prefix + "-template-edited"), ("sync", true));
        await run.RemoveAsync("delete_template", "the test template", ("code", code));
    }

    private static async Task DangerousAsync(LiveRun run, string bot)
    {
        await run.PreviewAsync("ban_member", "an ID that is nobody", ("userId", NoSuchId));
        await run.PreviewAsync("unban_member", "an ID that is nobody", ("userId", NoSuchId));
        await run.PreviewAsync("kick_member", "the bot itself", ("userId", bot));
        await run.CallAsync("prune_members", "count only", ("days", 30), ("dryRun", true));
        await run.PreviewAsync("edit_server", "a new description", ("description", "live test"));
        await run.PreviewAsync("remove_integration", "an ID that is nothing", ("integrationId", NoSuchId));
        await run.PreviewUnknownAsync("consume_entitlement", "an ID that is nothing", "Unknown Entitlement", ("entitlementId", NoSuchId));
        await run.PreviewAsync("review_join_request", "an ID that is nothing", ("requestId", NoSuchId), ("action", "reject"));
        run.Skip("leave_server", "it would remove the bot from the server if preview mode failed");
    }

    /// <summary>Removes whatever an earlier or a broken run left under the test's name.</summary>
    private static async Task SweepAsync(LiveRun run)
    {
        foreach (var (kind, id) in await LeftAsync(run))
        {
            await run.QuietAsync(kind.Delete, [(kind.IdName, id), .. kind.Also]);
        }
    }

    /// <summary>
    /// What is on the server under the test's name. Each line is checked for the name itself, so a fault in a tool's own filtering
    /// cannot delete anything else. Invites and webhooks go with their channel.
    /// </summary>
    private static async Task<List<(Swept Kind, string Id)>> LeftAsync(LiveRun run)
    {
        List<Swept> kinds =
        [
            new("list_channels", [], "delete_channel", "channelId", [], AnyId()),
            new("list_roles", [], "delete_role", "roleId", [], AnyId()),
            new("get_events", [], "delete_event", "eventId", [], AnyId()),
            new("get_automod_rules", [], "delete_automod_rule", "ruleId", [], AnyId()),
            new("get_server", [("include", "templates")], "delete_template", "code", [], ListedTemplate()),
        ];
        foreach (var (kind, scope) in new[] { ("emoji", "server"), ("emoji", "application"), ("sticker", "server"), ("sound", "server") })
        {
            (string, object?)[] which = [("kind", kind), ("scope", scope)];
            kinds.Add(new("get_expressions", which, "delete_expression", "id", which, AnyId()));
        }

        List<(Swept Kind, string Id)> left = [];
        foreach (var kind in kinds)
        {
            foreach (var line in (await run.QuietAsync(kind.List, kind.Query)).Split('\n'))
            {
                if (Ours().IsMatch(line) && kind.Id.Match(line) is { Success: true } found)
                {
                    left.Add((kind, found.Groups[1].Value));
                }
            }
        }

        return left;
    }

    /// <summary>A kind of thing the run makes: how to list it and how to delete one.</summary>
    private sealed record Swept(string List, (string, object?)[] Query, string Delete, string IdName, (string, object?)[] Also, Regex Id);


    [GeneratedRegex(@"^Servers \(\d+\)", RegexOptions.Multiline)]
    private static partial Regex ServerCount();

    [GeneratedRegex("chordly[-_]live")]
    private static partial Regex Ours();

    [GeneratedRegex(@"\| code ([A-Za-z0-9_-]+)")]
    private static partial Regex ListedTemplate();

    [GeneratedRegex(@"ID:?\s*(\d{15,21})")]
    private static partial Regex AnyId();

    /// <summary>The ID of a changed occurrence, which the answer names without the word ID.</summary>
    [GeneratedRegex(@"changed occurrence (\d{15,21})")]
    internal static partial Regex ExceptionId();

    [GeneratedRegex(@"(?:Bot|User)?\s*ID:?\s*(\d{15,21})")]
    private static partial Regex BotId();

    [GeneratedRegex(@"(?:/channels/(?:\d+|@me)/\d+/|Message ID:?\s*|\(ID:\s*)(\d{15,21})")]
    private static partial Regex MessageId();

    [GeneratedRegex(@"Nickname:\s*(.+)")]
    private static partial Regex Nickname();

    [GeneratedRegex(@"discord\.gg/([A-Za-z0-9-]+)")]
    private static partial Regex InviteCode();

    [GeneratedRegex(@"(https://discord\.com/api/webhooks/\d+/[A-Za-z0-9_\-]+)")]
    private static partial Regex HookUrl();

    [GeneratedRegex(@"\(code ([A-Za-z0-9]+)\)")]
    private static partial Regex TemplateCode();
}
