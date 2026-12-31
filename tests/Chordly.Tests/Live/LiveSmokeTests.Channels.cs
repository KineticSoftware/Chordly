using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Chordly.Common;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>The channel steps: channels, permissions and overwrites, error hints, threads and forums, voice and stages.</summary>
public partial class LiveSmokeTests
{
    private static async Task CoverChannelsAsync(LiveRun run, string bot)
    {
        var guild = Environment.GetEnvironmentVariable("CHORDLY_LIVE_GUILD_ID")!;
        await run.OutsideRefusalAsync(
            "get_server", "a server that does not exist", "the test sends a made-up ID.", ["Discord error 10004", "No server with that ID exists"], ("guildId", NoSuchId));
        using var rest = LiveBot.CreateClient();
        await new ChannelSteps(run, rest, new LiveVoice.Gateways(LiveVoice.Intents), LiveBot.Token(Environment.GetEnvironmentVariable), guild, bot).RunAsync();
    }

    /// <summary>The steps on channels of their own: two categories, one channel of every kind, and a role.</summary>
    /// <param name="run">The run.</param>
    /// <param name="rest">The test bot's client, for what no tool shows.</param>
    /// <param name="gateways">Makes the connection the bot joins voice channels with.</param>
    /// <param name="token">The test bot's token, for that connection.</param>
    /// <param name="guild">ID of the test server, which is also the ID of its @everyone role.</param>
    /// <param name="bot">ID of the test bot.</param>
    internal sealed partial class ChannelSteps(LiveRun run, RestClient rest, GatewayFactory gateways, string token, string guild, string bot)
    {
        internal const string Name = Prefix + "-channels-";

        /// <summary>
        /// A reason that Discord only keeps when it was sent as it should be: a header holds no such characters by itself. The end
        /// tells this run's entries from those of the runs before.
        /// </summary>
        internal static readonly string Reason = "Live-Test: grüße ✓ 日本 " + Guid.NewGuid().ToString("N")[..8];

        /// <summary>Discord's own account, which exists and is in no ordinary server, so it is an unknown member and not an unknown user.</summary>
        private const string DiscordAccount = "643945264868098049";

        private const string MadeUp = "the test sends a made-up ID.", KeepsAccess = "Chordly keeps the bot from locking itself out.";
        private const ulong View = 1 << 10, Send = 1 << 11;

        /// <summary>The channels, in the order the steps read them.</summary>
        private sealed record Layout(
            string LooseVoice, string LooseText, string First, string Voice, string Stage, string Text, string Forum, string News, string Second, string Other);

        public async Task RunAsync()
        {
            if (await LayoutAsync() is not { } on)
            {
                return; // the failed call is in the report
            }

            await ListedAsync(on);
            await CreatedAsync(on);
            await EditedAsync(on);
            var posts = await PostsAsync(on);
            var role = await SaveAsync("save_role", "a role for the channel steps", ("name", Name + "role"), ("permissionNames", "VIEW_CHANNEL,SEND_MESSAGES"));
            if (role is not null)
            {
                await OverwritesAsync(on.Text, on.Voice, role);
                await HiddenAsync(on, role);
            }

            await UnknownThingsAsync(on);
            await ThreadsAsync(on);
            await run.Turns.TakeAsync(LiveTurns.Connection, () => VoiceAsync(on));
            if (posts is not null)
            {
                await SearchedAsync(on.Forum, posts);
                await PostEditedAsync(on.Forum, posts);
            }

            await MovedAsync(on, role);
            await DeletedAsync(on, role);
        }

        private async Task<string?> SaveAsync(string tool, string step, params (string Name, object? Value)[] arguments)
            => IdIn(await run.CallAsync(tool, step, arguments));

        /// <summary>
        /// Makes the channels, with every setting a new channel can be given. The order they are made in and their positions are
        /// mixed, so that neither is the order of the sidebar.
        /// </summary>
        private async Task<Layout?> LayoutAsync()
        {
            var looseVoice = await SaveAsync("save_channel", "a voice channel in no category", ("name", Name + "loose-voice"), ("type", "voice"));
            var looseText = await SaveAsync("save_channel", "a text channel in no category", ("name", Name + "loose-text"), ("type", "text"));
            var first = await SaveAsync("save_channel", "a first category", ("name", Name + "a"), ("type", "category"));
            var voice = await SaveAsync(
                "save_channel", "a voice channel with every setting", ("name", Name + "voice"), ("type", "voice"), ("categoryId", first), ("position", 0),
                ("bitrate", 32000), ("userLimit", 5), ("rtcRegion", "us-east"), ("videoQualityMode", "full"), ("slowmode", 10));
            var stage = await SaveAsync(
                "save_channel", "a stage with every setting", ("name", Name + "stage"), ("type", "stage"), ("categoryId", first), ("position", 1), ("bitrate", 40000), ("userLimit", 99));
            var text = await SaveAsync(
                "save_channel", "a text channel with every setting", ("name", Name + "text"), ("type", "text"), ("categoryId", first), ("position", 2), ("topic", "Grüße"),
                ("nsfw", true), ("slowmode", 30), ("defaultAutoArchiveDuration", 60), ("defaultThreadSlowmode", 15), ("reason", Reason));
            var forum = await SaveAsync(
                "save_channel", "a forum with every setting", ("name", Name + "forum"), ("type", "forum"), ("categoryId", first), ("position", 1), ("topic", "Be kind"),
                ("slowmode", 20), ("defaultSort", "CREATION_TIME"), ("defaultLayout", "GALLERY_VIEW"), ("defaultAutoArchiveDuration", 4320), ("defaultReactionEmoji", "👍"),
                ("defaultThreadSlowmode", 25), ("availableTags", new object[] { new { name = "alpha", emoji = "🔥" }, new { name = "beta", moderated = true } }));
            var news = await SaveAsync(
                "save_channel", "an announcement channel with settings", ("name", Name + "news"), ("type", "announcement"), ("categoryId", first), ("position", 0),
                ("topic", "News"), ("defaultAutoArchiveDuration", 1440));
            var second = await SaveAsync("save_channel", "a second category", ("name", Name + "b"), ("type", "category"));
            var other = await SaveAsync("save_channel", "a channel in the second category", ("name", Name + "other"), ("type", "text"), ("categoryId", second));
            await run.RefusalAsync(
                "save_channel", "a media channel", "Discord's API description leaves media (16) out of the types a new channel can have.", ["Discord error 50024"],
                ("name", Name + "media"), ("type", "media"), ("categoryId", first));

            return looseVoice is not null && looseText is not null && first is not null && voice is not null && stage is not null
                && text is not null && forum is not null && news is not null && second is not null && other is not null
                ? new(looseVoice, looseText, first, voice, stage, text, forum, news, second, other)
                : null;
        }

        /// <summary>The order was compared by hand with Discord's own app on 2026-12-30, and matched.</summary>
        private async Task ListedAsync(Layout on)
        {
            string[] sidebar = [on.LooseText, on.LooseVoice, on.First, on.News, on.Forum, on.Text, on.Voice, on.Stage, on.Second, on.Other];
            await run.JudgeAsync("list_channels", "the order of Discord's sidebar", all => InOrder(all, sidebar) ? null : "The channels are not all listed, or not in the order of the sidebar.", tries: 1);

            foreach (var (type, label, name, id) in new[]
            {
                ("text", "TEXT", "text", on.Text), ("announcement", "NEWS", "news", on.News), ("voice", "VOICE", "voice", on.Voice), ("stage", "STAGE", "stage", on.Stage), ("forum", "FORUM", "forum", on.Forum),
            })
            {
                await run.ExpectAsync("list_channels", $"type {type}, in one category", [Only(label, Name + name, id)], ("type", type), ("parentId", on.First));
            }

            await run.ExpectAsync("list_channels", "type category, by name", ["Retrieved 2 channels:", on.First, on.Second], ("type", "category"), ("nameContains", Name));
            await run.ExpectAsync("list_channels", "one category", ["Retrieved 5 channels:", on.News, on.Forum, on.Text, on.Voice, on.Stage], ("parentId", on.First));
            await run.ExpectAsync("list_channels", "by name, in capitals", [Only("TEXT", Name + "other", on.Other)], ("nameContains", (Name + "other").ToUpperInvariant()));
        }

        /// <summary>What Discord kept of the settings the channels were made with.</summary>
        private async Task CreatedAsync(Layout on)
        {
            await run.ExpectAsync(
                "get_channel", "a new text channel's settings",
                ["Type: TEXT", "Topic: Grüße", "NSFW: True", "Slowmode: 30s", "Default thread slowmode: 15s", "Default auto-archive: 60 minutes", "Category ID: " + on.First], ("channelId", on.Text));
            await ChannelKeptAsync("a new voice channel's settings", on.Voice, new()
            {
                ["type"] = 2,
                ["bitrate"] = 32000,
                ["user_limit"] = 5,
                ["rtc_region"] = "us-east",
                ["video_quality_mode"] = 2,
                ["rate_limit_per_user"] = 10,
                ["parent_id"] = on.First,
            });
            await run.ExpectAsync("get_channel", "a new voice channel", ["Type: VOICE", "Bitrate: 32000", "User Limit: 5", "Video quality: Full"], ("channelId", on.Voice));
            await ChannelKeptAsync("a new stage's settings", on.Stage, new() { ["type"] = 13, ["bitrate"] = 40000, ["user_limit"] = 99, ["parent_id"] = on.First });
            await ChannelKeptAsync("a new forum's settings", on.Forum, new()
            {
                ["type"] = 15,
                ["topic"] = "Be kind",
                ["rate_limit_per_user"] = 20,
                ["default_sort_order"] = 1,
                ["default_forum_layout"] = 2,
                ["default_auto_archive_duration"] = 4320,
                ["default_reaction_emoji"] = new JsonObject { ["emoji_id"] = null, ["emoji_name"] = "👍" },
                ["default_thread_rate_limit_per_user"] = 25,
                ["available_tags"] = new JsonArray(Tag("alpha", moderated: false, "🔥"), Tag("beta", moderated: true, null)),
            });
            await run.ExpectAsync(
                "get_channel", "a new forum, with its tags",
                ["Default sort: CreationDate", "Default layout: GalleryView", "Default reaction emoji: 👍", "Default thread slowmode: 25s", "Post needs a tag: no", "Tags (2):", "- alpha (ID: ", ") 🔥", "- beta (ID: ", "[moderators only]"],
                ("channelId", on.Forum));
            await ChannelKeptAsync("a new announcement channel's settings", on.News, new() { ["type"] = 5, ["topic"] = "News", ["default_auto_archive_duration"] = 1440 });
            await ChannelKeptAsync("a new channel's position", on.Text, new() { ["position"] = 2 });
        }

        private async Task EditedAsync(Layout on)
        {
            await run.CallAsync(
                "save_channel", "edit a text channel", ("channelId", on.Text), ("name", Name + "text-edited"), ("topic", string.Empty), ("nsfw", false), ("slowmode", 0),
                ("defaultAutoArchiveDuration", 10080), ("reason", Reason));
            await ChannelKeptAsync("the edited text channel", on.Text, new()
            {
                ["name"] = Name + "text-edited",
                ["topic"] = null,
                ["nsfw"] = false,
                ["rate_limit_per_user"] = 0,
                ["default_auto_archive_duration"] = 10080,
            });
            await LoggedAsync("why a channel was edited", "ChannelUpdate", on.Text);
            // After the line above the log is up to date, so this one is not waited for.
            await run.ExpectAsync("get_audit_log", "why a channel was made", [Logged], ("actionType", "ChannelCreate"), ("targetId", on.Text), ("limit", 25));
            await run.CallAsync("save_channel", "change a position", ("channelId", on.Text), ("position", 7));
            await ChannelKeptAsync("the changed position", on.Text, new() { ["position"] = 7 });

            await run.CallAsync(
                "save_channel", "edit a voice channel", ("channelId", on.Voice), ("bitrate", 64000), ("userLimit", 0), ("rtcRegion", string.Empty), ("videoQualityMode", "auto"));
            await ChannelKeptAsync("the edited voice channel", on.Voice, new() { ["bitrate"] = 64000, ["user_limit"] = 0, ["rtc_region"] = null });
            await run.CallAsync("save_channel", "a stage for more than a new one can hold", ("channelId", on.Stage), ("userLimit", 10_000));
            await ChannelKeptAsync("the stage's new limit", on.Stage, new() { ["user_limit"] = 10_000 });
            await run.ExpectAsync("get_channel", "the edited voice channel's video quality", ["Video quality: Auto"], ("channelId", on.Voice));

            await run.CallAsync(
                "save_channel", "edit a forum", ("channelId", on.Forum), ("slowmode", 0), ("defaultSort", "RECENT_ACTIVITY"), ("defaultLayout", "LIST_VIEW"), ("defaultReactionEmoji", string.Empty),
                ("defaultTagSetting", "all"), ("requireTag", true));
            await ChannelKeptAsync("the edited forum", on.Forum, new()
            {
                ["rate_limit_per_user"] = 0,
                ["default_sort_order"] = 0,
                ["default_forum_layout"] = 1,
                ["default_reaction_emoji"] = null,
                ["default_tag_setting"] = "match_all",
                ["flags"] = 16,
            });
            await run.ExpectAsync("get_channel", "a forum whose posts need a tag", ["Post needs a tag: yes", "Default reaction emoji: none"], ("channelId", on.Forum));
            await run.RefusalAsync(
                "create_thread", "a post without the tag it needs", "the forum was just told that every post needs a tag.", ["Discord error 40067"],
                ("channelId", on.Forum), ("name", Name + "untagged"), ("content", "no tag"));
        }

        /// <summary>Changes the forum's tags and makes three posts, early on: Discord's search finds a new post only after a while.</summary>
        private async Task<ForumPosts?> PostsAsync(Layout on)
        {
            var shown = await run.CallAsync("get_channel", "the tags of a new forum", ("channelId", on.Forum)) ?? string.Empty;
            if (IdIn(shown, TagId("alpha")) is not { } alpha || IdIn(shown, TagId("beta")) is not { } beta)
            {
                run.Fail("save_channel", "change a forum's tags", "The tags the forum was made with are not there.");
                return null;
            }

            await run.CallAsync("save_channel", "change, delete and add tags", ("channelId", on.Forum), ("availableTags", new object[]
            {
                new { id = alpha, name = "alpha-2", moderated = true, emoji = string.Empty }, new { id = beta, delete = true }, new { name = "gamma", emoji = "🎵" },
            }));
            await run.CallAsync(
                "save_channel", "add a tag and let posts have none", ("channelId", on.Forum), ("defaultTagSetting", string.Empty), ("requireTag", false), ("availableTags", new object[] { new { name = "delta" } }));
            var renamed = Tag("alpha-2", moderated: true, null);
            renamed["id"] = alpha;
            await ChannelKeptAsync("the changed tags, and those left out", on.Forum, new()
            {
                ["flags"] = 0,
                ["default_tag_setting"] = "match_some", // Discord's default, which null puts back
                ["available_tags"] = new JsonArray(renamed, Tag("gamma", moderated: false, "🎵"), Tag("delta", moderated: false, null)),
            });
            if (IdIn(await run.QuietAsync("get_channel", ("channelId", on.Forum)), TagId("gamma")) is not { } gamma)
            {
                return null; // the check above says so
            }

            var one = await SaveAsync(
                "create_thread", "a post with a tag and its own settings", ("channelId", on.Forum), ("name", Name + "post one"), ("content", "one"), ("tagIds", gamma), ("autoArchiveMinutes", 60), ("slowmode", 5));
            // Discord sorts posts by the whole second they were made in (F-063), so no two of these may share one.
            await Task.Delay(s_postGap, LiveStop.Token);
            var two = await SaveAsync("create_thread", "a post with two tags", ("channelId", on.Forum), ("name", Name + "post two"), ("content", "two"), ("tagIds", $"{gamma},{alpha}"));
            await Task.Delay(s_postGap, LiveStop.Token);
            var three = await SaveAsync("create_thread", "a post without tags", ("channelId", on.Forum), ("name", Name + "post three"), ("content", "three"));
            if (one is null || two is null || three is null)
            {
                return null;
            }

            await ThreadKeptAsync("create_thread", "the post's tag and settings", one, new()
            {
                ["type"] = 11,
                ["parent_id"] = on.Forum,
                ["applied_tags"] = new JsonArray(gamma),
                ["rate_limit_per_user"] = 5,
                ["thread_metadata"] = new JsonObject { ["auto_archive_duration"] = 60 },
            });
            await ThreadKeptAsync("save_channel", "a post starts with the forum's slowmode for new threads", three, new() { ["rate_limit_per_user"] = 25 });
            return new(one, two, three, alpha, gamma);
        }

        /// <summary>The time between two posts whose order is checked: over a second, with room for a request that is quicker than the one before.</summary>
        private static readonly TimeSpan s_postGap = TimeSpan.FromSeconds(2);

        private sealed record ForumPosts(string One, string Two, string Three, string Alpha, string Gamma);

        /// <summary>What an overwrite does, for a role, for @everyone and for the bot itself.</summary>
        private async Task OverwritesAsync(string channel, string voice, string role)
        {
            (string, object?) here = ("channelId", channel), everyone = ("targetId", guild), itself = ("targetId", bot);
            await run.CallAsync(
                "set_channel_permissions", "raw bits, for a role", here, ("targetType", "role"), ("targetId", role), ("allowRaw", "1024"), ("denyRaw", "2048"), ("reason", Reason));
            await run.ExpectAsync("get_channel", "a role's overwrite", [Overwrite("Role " + Name + "role", role, "View Channels (1024)", "Send Messages (2048)")], here);
            await PermissionsAsync("of a role that may not send here", has: View, lacks: Send, ("roleId", role), here);
            await LoggedAsync("why permissions were set", "ChannelOverwriteCreate", channel);
            await run.CallAsync("remove_channel_permissions", "of a role", here, ("targetType", "role"), ("targetId", role));
            await PermissionsAsync("of the role, with the overwrite gone", has: View | Send, lacks: 0, ("roleId", role), here);
            await run.LacksAsync("get_channel", "with the role's overwrite gone", [role], here);

            var held = Bits(await run.QuietAsync("get_permissions", ("memberId", bot))) ?? ulong.MaxValue;
            // Priority Speaker, Mention Everyone and Bypass Slowmode: nothing asks for these when the bot is invited.
            if (Array.Find([1UL << 8, 1UL << 17, 1UL << 52], bit => (held & bit) == 0) is var missing and not 0)
            {
                await run.RefusalAsync(
                    "set_channel_permissions", "a permission the bot does not hold", "a bot can only give or take what it holds itself.", ["Discord error 50013", "This tool needs: View Channels, Manage Roles"],
                    here, ("targetType", "role"), ("targetId", role), ("allowRaw", missing.ToString(CultureInfo.InvariantCulture)));
            }
            else
            {
                run.Fail("set_channel_permissions", "a permission the bot does not hold", "The bot holds every permission this could be tried with.");
            }

            await run.SafeRefusalAsync(
                "set_channel_permissions", "hide a channel from the bot", KeepsAccess, ["Refusing to deny the bot itself"], here, ("targetType", "member"), itself, ("denyPermissions", "VIEW_CHANNEL"));
            await run.SafeRefusalAsync(
                "set_channel_permissions", "keep the bot from joining a voice channel", KeepsAccess, ["Refusing to deny the bot itself", "Connect"], ("channelId", voice), ("targetType", "member"), itself, ("denyPermissions", "CONNECT"));
            await run.SafeRefusalAsync(
                "set_channel_permissions", "hide a channel from everyone, the bot too", KeepsAccess, ["Refusing to deny View Channels (1024) to @everyone", "First allow those permissions for the bot itself"],
                here, ("targetType", "role"), everyone, ("denyPermissions", "VIEW_CHANNEL"));

            await run.CallAsync("set_channel_permissions", "by name, for the bot itself", here, ("targetType", "member"), itself, ("allowPermissions", "VIEW_CHANNEL"));
            var allowed = Overwrite("Member", bot, "View Channels (1024)", "none");
            await run.ExpectAsync("get_channel", "a member's overwrite", [allowed], here);
            // Not on the word of the tool alone: without its own overwrite the bot could not undo the next step.
            if ((await run.QuietAsync("get_channel", here)).Contains(allowed, StringComparison.Ordinal))
            {
                await run.CallAsync(
                    "set_channel_permissions", "hide a channel from everyone else", here, ("targetType", "role"), everyone, ("denyPermissions", "VIEW_CHANNEL"));
                await PermissionsAsync("of the bot, which is let in by its own overwrite", has: View | Send, lacks: 0, ("memberId", bot), here);
                await PermissionsAsync("of a role that cannot see the channel, as written", has: Send, lacks: View, ("roleId", role), here, ("includeImplicit", false));
                await PermissionsAsync("of a role that cannot see the channel, in effect", has: 0, lacks: View | Send, ("roleId", role), here, ("includeImplicit", true));
                await run.CallAsync("remove_channel_permissions", "show it to everyone again", here, ("targetType", "role"), everyone);
            }

            await run.CallAsync("set_channel_permissions", "in place of the one before", here, ("targetType", "member"), itself, ("denyRaw", "2048"));
            await run.ExpectAsync("get_channel", "the overwrite that took its place", [Overwrite("Member", bot, "none", "Send Messages (2048)")], here);
            await run.RefusalAsync(
                "send_message", "where the bot may not", "an overwrite just took Send Messages away from the bot.", ["Discord error 50013", "This tool needs: View Channels, Send Messages"], here, ("content", "not sent"));
            await run.CallAsync("remove_channel_permissions", "of a member", here, ("targetType", "member"), itself);
            await run.LacksAsync("get_channel", "with no overwrite left", ["Permission overwrites"], here);
        }

        /// <summary>
        /// Hides a channel from the bot in a way it can always undo: the channel is hidden from a role, and only then is the bot given
        /// the role. Taking the role back, or deleting it, needs no access to the channel. Discord leaves such a channel out of its list.
        /// </summary>
        private async Task HiddenAsync(Layout on, string role)
        {
            if (await SaveAsync("save_channel", "a channel to hide from the bot", ("name", Name + "hidden"), ("type", "text"), ("categoryId", on.First)) is not { } hidden)
            {
                return;
            }

            await run.CallAsync(
                "set_channel_permissions", "hide a channel from a role the bot does not have", ("channelId", hidden), ("targetType", "role"), ("targetId", role), ("denyPermissions", "VIEW_CHANNEL"));
            try
            {
                await run.CallAsync("edit_member", "give the bot the role that cannot see it", ("userId", bot), ("addRoleIds", role));
                await UntilAsync(async () => !(await ListsAsync(hidden)));
                await run.LacksAsync("list_channels", "leaves out a channel the bot cannot view", [hidden], ("parentId", on.First));
                await run.RefusalAsync(
                    "get_channel", "a channel the bot cannot view", "the bot has a role this channel is hidden from.", ["Discord error 50001", "check that the bot can view it"], ("channelId", hidden));
                await run.SafeRefusalAsync(
                    "set_channel_permissions", "hide a channel from a role the bot has", KeepsAccess, ["Refusing to deny View Channels (1024) to a role the bot holds"],
                    ("channelId", on.Text), ("targetType", "role"), ("targetId", role), ("denyPermissions", "VIEW_CHANNEL"));
            }
            finally
            {
                await LiveStop.PutBackAsync(async () =>
                {
                    await run.CallAsync("edit_member", "take that role back", ("userId", bot), ("removeRoleIds", role));
                    if (!await UntilAsync(() => ListsAsync(hidden)))
                    {
                        await run.QuietAsync("delete_role", ("roleId", role)); // the other way back
                    }
                });
            }

            await run.ExpectAsync("list_channels", "lists it again when the bot can view it", [Only("TEXT", Name + "hidden", hidden)], ("nameContains", Name + "hidden"));
            await run.RemoveAsync("delete_channel", "the channel that was hidden", ("channelId", hidden));

            async Task<bool> ListsAsync(string channel)
                => (await run.QuietAsync("list_channels", ("nameContains", Name + "hidden"))).Contains(channel, StringComparison.Ordinal);
        }

        /// <summary>What the tools make of Discord's error codes for things that are not there.</summary>
        private async Task UnknownThingsAsync(Layout on)
        {
            await run.RefusalAsync("get_channel", "a channel that does not exist", MadeUp, ["Discord error 10003", "No channel with that ID exists"], ("channelId", NoSuchId));
            await run.RefusalAsync(
                "read_messages", "a message that does not exist", MadeUp, ["Discord error 10008", "No message with that ID exists in that channel."], ("channelId", on.Text), ("messageId", NoSuchId));
            await run.RefusalAsync("get_members", "a user who does not exist", MadeUp, ["Discord error 10013", "No such member or user."], ("userId", NoSuchId));
            await run.SafeRefusalAsync(
                "set_channel_permissions", "for a user who is not in the server", "Discord's own account is not a member.", ["Discord error 10007", "No such member or user."],
                ("channelId", on.Text), ("targetType", "member"), ("targetId", DiscordAccount), ("allowPermissions", "VIEW_CHANNEL"));
            await run.RefusalAsync(
                "save_channel", "a name that is too long", "a channel's name has at most 100 characters.", ["Discord error 50035", "name: "], ("channelId", on.Other), ("name", new string('x', 101)));
        }

        private async Task ThreadsAsync(Layout on)
        {
            var message = IdIn(await run.CallAsync("send_message", "to start a thread from", ("channelId", on.Text), ("content", "a thread starts here")), MessageId());
            var started = await SaveAsync(
                "create_thread", "from a message", ("channelId", on.Text), ("name", Name + "from-message"), ("messageId", message), ("autoArchiveMinutes", 1440), ("slowmode", 7), ("reason", Reason));
            var plain = await SaveAsync("create_thread", "public, on its own", ("channelId", on.Text), ("name", Name + "plain"), ("visibility", "public"));
            var secret = await SaveAsync(
                "create_thread", "private", ("channelId", on.Text), ("name", Name + "private"), ("visibility", "private"), ("invitable", false), ("autoArchiveMinutes", 4320));
            if (message is not null && started is not null)
            {
                await ThreadKeptAsync("create_thread", "the thread from a message", started, new()
                {
                    ["id"] = message,
                    ["type"] = 11,
                    ["parent_id"] = on.Text,
                    ["rate_limit_per_user"] = 7,
                    ["thread_metadata"] = new JsonObject { ["auto_archive_duration"] = 1440, ["archived"] = false },
                });
                await LoggedAsync("why a thread was started", "ThreadCreate", started);
                await run.CallAsync("save_channel", "rename and lock a thread", ("channelId", started), ("name", Name + "locked"), ("slowmode", 0), ("locked", true), ("autoArchiveDuration", 10080));
                await ThreadKeptAsync("save_channel", "the locked thread", started, new()
                {
                    ["name"] = Name + "locked",
                    ["rate_limit_per_user"] = 0,
                    ["thread_metadata"] = new JsonObject { ["locked"] = true, ["auto_archive_duration"] = 10080 },
                });
                await run.ExpectAsync("get_channel", "the locked thread", ["Type: THREAD", "Locked: True", "Parent channel ID: " + on.Text], ("channelId", started));
            }

            if (plain is not null && secret is not null)
            {
                await ThreadKeptAsync("save_channel", "a thread starts with the channel's slowmode for new threads", plain, new() { ["type"] = 11, ["rate_limit_per_user"] = 15 });
                await ThreadKeptAsync("create_thread", "the private thread", secret, new()
                {
                    ["type"] = 12,
                    ["thread_metadata"] = new JsonObject { ["invitable"] = false, ["auto_archive_duration"] = 4320 },
                });
                await run.CallAsync("save_channel", "let members add others", ("channelId", secret), ("invitable", true), ("autoArchiveDuration", 60));
                await ThreadKeptAsync("save_channel", "members may add others", secret, new() { ["thread_metadata"] = new JsonObject { ["invitable"] = true, ["auto_archive_duration"] = 60 } });
                await JoinedAndLeftAsync(plain);
                await ThreadsListedAsync(on.Text, plain, secret);
            }

            await NewsThreadsAsync(on.News);
        }

        /// <summary>Both forms of joining and leaving: the bot by itself, and by its ID as any other member.</summary>
        private async Task JoinedAndLeftAsync(string thread)
        {
            var here = ("channelId", (object?)thread);
            await run.ExpectAsync("get_channel", "whoever starts a thread is in it", [InThread(bot)], here);
            await run.CallAsync("remove_thread_member", "the bot leaves", ("threadId", thread));
            await run.ExpectSoonAsync("get_channel", "the thread the bot left", [InThread()], here);
            await run.CallAsync("add_thread_member", "the bot joins", ("threadId", thread));
            await run.ExpectSoonAsync("get_channel", "the thread the bot joined", [InThread(bot)], here);
            await run.CallAsync("remove_thread_member", "a member, by ID", ("threadId", thread), ("userId", bot));
            await run.ExpectSoonAsync("get_channel", "the thread a member was taken out of", [InThread()], here);
            await run.CallAsync("add_thread_member", "a member, by ID", ("threadId", thread), ("userId", bot));
            await run.ExpectSoonAsync("get_channel", "the thread a member was added to", [InThread(bot)], here);
        }

        private async Task ThreadsListedAsync(string channel, string plain, string secret)
        {
            var here = ("channelId", (object?)channel);
            await run.ExpectAsync("list_threads", "active, of a channel", ["active threads in #" + Name + "text-edited", $"(ID: {plain})", $"(ID: {secret})"], here);
            await run.ExpectAsync("list_threads", "active, of the server", ["active threads in the server", $"(ID: {plain})", "Channel: #" + Name + "text-edited"]);
            foreach (var thread in (string[])[plain, secret])
            {
                await run.CallAsync("save_channel", "archive a thread of each kind", ("channelId", thread), ("archived", true));
            }

            await run.ExpectAsync("get_channel", "an archived thread", ["Archived: True"], ("channelId", plain));
            await run.ExpectSoonAsync("list_threads", "archived and public", ["archived threads in #" + Name + "text-edited", $"(ID: {plain})", "Archived: True"], here, ("status", "archived"));
            await run.LacksAsync("list_threads", "archived and public, without the private one", [secret], here, ("status", "archived"));
            await run.ExpectSoonAsync("list_threads", "archived and private", [$"(ID: {secret})"], here, ("status", "private"));
            await run.LacksAsync("list_threads", "active, without the archived ones", [plain, secret], here);
            await run.CallAsync("save_channel", "take a thread out of the archive", ("channelId", plain), ("archived", false));
            await run.ExpectAsync("get_channel", "a thread out of the archive", ["Archived: False"], ("channelId", plain));
            await run.ExpectAsync("delete_channel", "a thread", ["Deleted THREAD channel: " + Name + "plain"], ("channelId", plain));
        }

        /// <summary>In an announcement channel a thread is of a type of its own (10), whichever way it was started.</summary>
        private async Task NewsThreadsAsync(string news)
        {
            var message = IdIn(await run.CallAsync("send_message", "an announcement to discuss", ("channelId", news), ("content", "news")), MessageId());
            if (await SaveAsync("create_thread", "from an announcement", ("channelId", news), ("name", Name + "about-news"), ("messageId", message)) is { } started)
            {
                await ThreadKeptAsync("create_thread", "the thread from an announcement", started, new() { ["type"] = 10, ["parent_id"] = news });
            }

            if (await SaveAsync("create_thread", "on its own in an announcement channel", ("channelId", news), ("name", Name + "news-thread")) is { } alone)
            {
                await ThreadKeptAsync("create_thread", "the thread in an announcement channel", alone, new() { ["type"] = 10, ["parent_id"] = news });
            }
        }

        /// <summary>Voice and stage: the bot joins over the gateway, sends no audio, and the tools act on the bot itself.</summary>
        private async Task VoiceAsync(Layout on)
        {
            await run.ExpectAsync("get_members", "a member who is not in voice", [NotInVoice], Me(voice: true));
            await run.RefusalAsync(
                "edit_member", "mute a member who is not in voice", "the bot is in no voice channel.", ["Discord error 40032", "The user is not connected to a voice channel."], Me(("mute", true)));
            try
            {
                await using var voice = await run.Gateway.ConnectAsync(() => LiveVoice.ConnectAsync(gateways, token, guild));
                await StatusAsync(voice, on.Voice);
                try
                {
                    await InVoiceAsync(voice, on);
                }
                finally
                {
                    // Discord keeps a server mute after the member leaves, and lifts one only while they are in voice.
                    await LiveStop.PutBackAsync(() => run.QuietAsync("edit_member", Me(("mute", false), ("deafen", false))));
                }

                await OnStageAsync(voice, on.Stage);
            }
            catch (Exception e) when (LiveStop.IsFailedRequest(e) || e is TimeoutException or InvalidOperationException or System.Net.WebSockets.WebSocketException)
            {
                run.Fail("edit_voice_state", "join a voice channel over the gateway", e.Message);
            }

            await StageEventAsync(on.Stage);
        }

        private async Task StatusAsync(LiveVoice voice, string channel)
        {
            const string Status = "chordly live grüße";
            await run.CallAsync("save_channel", "set a voice channel's status line", ("channelId", channel), ("voiceStatus", Status), ("reason", Reason));
            run.Check("save_channel", "the status line Discord reports", await voice.HearsStatusAsync(channel, Status), "Discord did not report the new status line.");
            await run.ExpectSoonAsync("get_audit_log", "why a status line was set", [Logged], ("actionType", "192"), ("userId", bot), ("limit", 25));
            await run.CallAsync("save_channel", "clear a voice channel's status line", ("channelId", channel), ("voiceStatus", string.Empty));
            run.Check("save_channel", "the cleared status line", await voice.HearsStatusAsync(channel, string.Empty), "Discord did not report that the status line is gone.");
        }

        private async Task InVoiceAsync(LiveVoice voice, Layout on)
        {
            await voice.JoinAsync(on.Voice);
            await run.ExpectSoonAsync("get_members", "a member in voice", [InVoice(on.Voice, muted: false, deafened: false)], Me(voice: true));
            await run.CallAsync("edit_member", "mute and deafen", Me(("mute", true), ("deafen", true), ("reason", Reason)));
            await run.ExpectSoonAsync("get_members", "muted and deafened", [InVoice(on.Voice, muted: true, deafened: true)], Me(voice: true));
            await LoggedAsync("why a member was muted", "GuildUserUpdate", bot);
            await run.CallAsync("edit_member", "unmute and undeafen", Me(("mute", false), ("deafen", false)));
            await run.ExpectSoonAsync("get_members", "no longer muted or deafened", [InVoice(on.Voice, muted: false, deafened: false)], Me(voice: true));
            await run.CallAsync("edit_member", "move to another voice channel", Me(("voiceChannelId", on.LooseVoice)));
            await run.ExpectSoonAsync("get_members", "moved", [InVoice(on.LooseVoice, muted: false, deafened: false)], Me(voice: true));
            await run.CallAsync("edit_member", "disconnect", Me(("voiceChannelId", string.Empty)));
            await run.ExpectSoonAsync("get_members", "disconnected", [NotInVoice], Me(voice: true));
            await run.CallAsync("edit_member", "disconnect a member who is not in voice", Me(("voiceChannelId", string.Empty)));
        }

        private async Task OnStageAsync(LiveVoice voice, string stage)
        {
            var here = ("channelId", (object?)stage);
            await run.ExpectAsync("get_channel", "a stage that is not live", ["Type: STAGE", "No live stage."], here);
            await run.ExpectAsync(
                "set_stage_instance", "start one, for members only and without a notice", ["Started the stage in channel " + stage, "First topic (GuildOnly)"],
                here, ("topic", "First topic"), ("privacy", "guild_only"), ("sendStartNotification", false), ("reason", Reason));
            await run.ExpectAsync("get_channel", "a live stage", ["Live stage: First topic (GuildOnly)"], here);
            await LoggedAsync("why a stage was started", "StageInstanceCreate", null);

            // The bot itself and a member by ID are two routes of Discord's.
            foreach (var (who, member) in new[] { ("the bot itself", null), ("a member, by ID", bot) })
            {
                // Each time anew, as Discord once took the bot out of the stage between the two.
                await voice.JoinAsync(stage);
                await run.ExpectSoonAsync("get_members", "in the audience of a stage: " + who, [OnStage(stage, suppressed: true)], Me(voice: true));
                await run.CallAsync("edit_voice_state", "let speak: " + who, here, ("suppress", false), ("userId", member));
                await run.ExpectSoonAsync("get_members", "allowed to speak: " + who, [OnStage(stage, suppressed: false)], Me(voice: true));
                await run.CallAsync("edit_voice_state", "back to the audience: " + who, here, ("suppress", true), ("userId", member));
                await run.ExpectSoonAsync("get_members", "back in the audience: " + who, [OnStage(stage, suppressed: true)], Me(voice: true));
            }

            if (run.Steps.Any(step => step.Tool == "edit_voice_state" && LiveRun.Fails(step)))
            {
                run.Fail("edit_voice_state", "what the bot was told of its place in voice", voice.Losses);
            }

            await run.ExpectAsync("set_stage_instance", "change the topic of a live stage", ["Updated the stage in channel " + stage, "Second topic (GuildOnly)"], here, ("topic", "Second topic"));
            await run.ExpectAsync("get_channel", "a live stage with its new topic", ["Live stage: Second topic (GuildOnly)"], here);
            await run.CallAsync("end_stage_instance", "end a stage", here, ("reason", Reason));
            await LoggedAsync("why a stage was ended", "StageInstanceDelete", null);
            await run.ExpectAsync("get_channel", "a stage that has ended", ["No live stage."], here);
        }

        private async Task StageEventAsync(string stage)
        {
            var start = DateTimeOffset.UtcNow.AddDays(1).ToString("o", CultureInfo.InvariantCulture);
            if (await SaveAsync("save_event", "for a stage", ("name", Name + "event"), ("entityType", "stage"), ("channelId", stage), ("scheduledStartTime", start)) is not { } planned)
            {
                return;
            }

            await run.CallAsync("set_stage_instance", "start a scheduled event", ("channelId", stage), ("topic", "The event"), ("eventId", planned));
            await run.KeptAsync("set_stage_instance", "the stage of the event", rest, $"/stage-instances/{ulong.Parse(stage, CultureInfo.InvariantCulture)}", new() { ["guild_scheduled_event_id"] = planned, ["topic"] = "The event", ["privacy_level"] = 2 });
            await run.CallAsync("end_stage_instance", "end the event's stage", ("channelId", stage));
            // Discord may already have finished the event with its stage; either way it must be off the list.
            await run.QuietAsync("delete_event", ("eventId", planned));
            await run.LacksAsync("get_events", "without the stage's event", [planned]);
        }

        private async Task SearchedAsync(string forum, ForumPosts posts)
        {
            var betweenSearches = TimeSpan.FromSeconds(6); // later searches have to wait for every one of these
            (string, object?) here = ("channelId", forum), words = ("search", "post"), byAge = ("sortBy", "creation_time"), oldest = ("sortOrder", "asc");
            // It took Discord minutes to index a post when this was first tried (F-033), so this waits longer than one ExpectSoonAsync.
            for (var waits = 0; waits < 4; waits++)
            {
                if (await UntilAsync(async () => (await run.QuietAsync("list_threads", here, words)).Contains("Found 3 posts", StringComparison.Ordinal), betweenSearches))
                {
                    break;
                }
            }

            string[] all = ["Found 3 posts:", posts.One, posts.Two, posts.Three];
            await run.ExpectSoonAsync("list_threads", "search by words", all, here, words);
            foreach (var sort in (string[])["relevance", "last_message_time", "archive_time"])
            {
                await run.ExpectAsync("list_threads", "search, sorted by " + sort, all, here, words, ("sortBy", sort));
            }

            // A post can be found a while before it is in its place.
            await run.CallAsync("list_threads", "search, oldest first", here, words, byAge, oldest);
            var ordered = await UntilAsync(async () => InOrder(await run.QuietAsync("list_threads", here, words, byAge, oldest), posts.One, posts.Two, posts.Three), betweenSearches);
            run.Check("list_threads", "the oldest post is first", ordered, "The posts are not from old to new.");
            var down = await run.CallAsync("list_threads", "search, newest first", here, words, byAge, ("sortOrder", "desc")) ?? string.Empty;
            run.Check("list_threads", "the newest post is first", InOrder(down, posts.Three, posts.Two, posts.One), "The posts are not from new to old.");

            var tags = ("tagIds", (object?)$"{posts.Gamma},{posts.Alpha}");
            await run.ExpectAsync("list_threads", "posts with one tag", ["Found 2 posts:", posts.One, posts.Two], here, ("tagIds", posts.Gamma));
            await run.ExpectAsync("list_threads", "posts with all of two tags", ["Found 1 posts:", posts.Two], here, tags, ("tagSetting", "all"));
            await run.ExpectAsync("list_threads", "posts with any of two tags", ["Found 2 posts:", posts.One, posts.Two], here, tags, ("tagSetting", "any"));
            await run.ExpectAsync("list_threads", "posts after one", ["Found 2 posts:", posts.Two, posts.Three], here, ("minId", posts.One));
            await run.ExpectAsync("list_threads", "posts before one", ["Found 2 posts:", posts.One, posts.Two], here, ("maxId", posts.Three));
            await run.ExpectSoonAsync("list_threads", "the second post alone", ["Found 1 posts (there are more", posts.Two], here, byAge, oldest, ("offset", 1), ("limit", 1));
        }

        private async Task PostEditedAsync(string forum, ForumPosts posts)
        {
            await run.CallAsync(
                "save_channel", "pin and lock a post, with another tag", ("channelId", posts.One), ("pinned", true), ("locked", true), ("tagIds", posts.Alpha), ("autoArchiveDuration", 1440));
            await ThreadKeptAsync("save_channel", "the pinned post", posts.One, new()
            {
                ["flags"] = 2,
                ["applied_tags"] = new JsonArray(posts.Alpha),
                ["parent_id"] = forum,
                ["thread_metadata"] = new JsonObject { ["locked"] = true, ["auto_archive_duration"] = 1440 },
            });
            await run.CallAsync("save_channel", "unpin and unlock it, with no tag", ("channelId", posts.One), ("pinned", false), ("locked", false), ("tagIds", string.Empty));
            await ThreadKeptAsync("save_channel", "the post without all that", posts.One, new() { ["flags"] = 0, ["applied_tags"] = new JsonArray(), ["thread_metadata"] = new JsonObject { ["locked"] = false } });
        }

        private async Task MovedAsync(Layout on, string? role)
        {
            var text = ("channelId", (object?)on.Text);
            await run.CallAsync("save_channel", "into another category", text, ("categoryId", on.Second));
            await ChannelKeptAsync("the channel in another category", on.Text, new() { ["parent_id"] = on.Second });
            await run.CallAsync("save_channel", "out of its category", text, ("categoryId", string.Empty));
            await ChannelKeptAsync("the channel in no category", on.Text, new() { ["parent_id"] = null });
            await run.CallAsync("reorder_channels", "into a category", ("moves", new object[] { new { channelId = on.Text, parentId = on.First, position = 5 } }), ("reason", Reason));
            await run.ExpectAsync("list_channels", "the category it was moved into", [on.Text], ("parentId", on.First));
            await LoggedAsync("why a channel was moved", "ChannelUpdate", on.Text);

            await run.ExpectAsync(
                "reorder_channels", "two channels change places", ["Moved 2 channels."], ("moves", new object[] { new { channelId = on.News, position = 4 }, new { channelId = on.Forum, position = 0 } }));
            await run.JudgeAsync("list_channels", "the two have changed places", moved => InOrder(moved, on.Forum, on.News) ? null : "The channels are in the order they were in.", tries: 1, ("parentId", on.First));

            await run.RefusalAsync(
                "reorder_channels", "two channels into another category at once", "Discord moves one channel to another category per call.", ["Discord error 40009"],
                ("moves", new object[] { new { channelId = on.Text, parentId = on.Second }, new { channelId = on.News, parentId = on.Second } }));

            if (role is not null)
            {
                await run.CallAsync(
                    "set_channel_permissions", "on a category", ("channelId", on.Second), ("targetType", "role"), ("targetId", role), ("denyPermissions", "ADD_REACTIONS"));
                await run.CallAsync(
                    "reorder_channels", "into a category, with its permissions", ("moves", new object[] { new { channelId = on.Text, parentId = on.Second, lockPermissions = true } }));
                await run.ExpectAsync(
                    "get_channel", "a channel with its category's permissions", ["Category ID: " + on.Second, Overwrite("Role " + Name + "role", role, "none", "Add Reactions (64)")], text);
            }
        }

        private async Task DeletedAsync(Layout on, string? role)
        {
            await run.ExpectAsync("delete_channel", "a category with a channel in it", ["Deleted category: " + Name + "b"], ("channelId", on.Second), ("reason", Reason));
            await run.LacksAsync("get_channel", "a channel whose category is gone", ["Category ID"], ("channelId", on.Other));
            await run.ExpectAsync("list_channels", "still lists that channel", [Only("TEXT", Name + "other", on.Other)], ("nameContains", Name + "other"));
            await LoggedAsync("why a category was deleted", "ChannelDelete", on.Second);

            foreach (var (label, name, id) in new[]
            {
                ("VOICE", "loose-voice", on.LooseVoice), ("TEXT", "loose-text", on.LooseText), ("VOICE", "voice", on.Voice), ("STAGE", "stage", on.Stage),
                ("TEXT", "text-edited", on.Text), ("FORUM", "forum", on.Forum), ("NEWS", "news", on.News), ("TEXT", "other", on.Other),
            })
            {
                await run.ExpectAsync("delete_channel", name, [$"Deleted {label} channel: {Name}{name}"], ("channelId", id));
            }

            await run.ExpectAsync("delete_channel", "an empty category", ["Deleted category: " + Name + "a"], ("channelId", on.First));
            await run.ExpectAsync("list_channels", "none of them is left", ["No channels match."], ("nameContains", Name));
            if (role is not null)
            {
                await run.RemoveAsync("delete_role", "the channel steps' role", ("roleId", role));
            }
        }

        private Task ChannelKeptAsync(string step, string channel, JsonObject expected) => ThreadKeptAsync("save_channel", step, channel, expected);

        private Task ThreadKeptAsync(string tool, string step, string channel, JsonObject expected)
            => run.KeptAsync(tool, step, rest, $"/channels/{ulong.Parse(channel, CultureInfo.InvariantCulture)}", expected);

        /// <summary>Checks that the audit log has the reason. An entry can be a moment late, so this asks again for a while.</summary>
        private Task LoggedAsync(string step, string action, string? target)
            => run.ExpectSoonAsync("get_audit_log", step, [Logged], ("actionType", action), ("userId", bot), ("targetId", target), ("limit", 25));

        private Task<bool> PermissionsAsync(string step, ulong has, ulong lacks, params (string Name, object? Value)[] arguments)
            => run.JudgeAsync(
                "get_permissions", step, answer => Bits(answer) is { } bits && (bits & has) == has && (bits & lacks) == 0 ? null : $"It should hold {has} and not {lacks}: {Bits(answer)}", tries: 1, arguments);

        private (string Name, object? Value)[] Me(params (string Name, object? Value)[] arguments) => [("userId", bot), .. arguments];

        private (string Name, object? Value)[] Me(bool voice) => Me(("includeVoiceState", voice));

        private static JsonObject Tag(string name, bool moderated, string? emoji) => new() { ["name"] = name, ["moderated"] = moderated, ["emoji_id"] = null, ["emoji_name"] = emoji };

        /// <summary>The permission number at the end of an answer of get_permissions; 0 when it says there are none.</summary>
        internal static ulong? Bits(string answer)
            => PermissionNumber().Match(answer) is { Success: true } number ? ulong.Parse(number.Groups[1].ValueSpan, CultureInfo.InvariantCulture)
                : answer.EndsWith(": none", StringComparison.Ordinal) ? 0
                : null;

        /// <summary>Whether a text holds all of these, each after the one before.</summary>
        internal static bool InOrder(string text, params string[] parts)
        {
            var from = 0;
            foreach (var part in parts)
            {
                var at = text.IndexOf(part, from, StringComparison.Ordinal);
                if (at < 0)
                {
                    return false;
                }

                from = at + part.Length;
            }

            return true;
        }

        // What the tools write, for the steps above; LiveChannelReadingTests holds each against the tool itself.
        internal static readonly string Logged = " | reason: " + Reason;

        internal const string NotInVoice = "Voice: not in a voice channel";

        internal static string Only(string label, string name, string id) => $"Retrieved 1 channels:\n- {label} channel: {name} (ID: {id})";

        internal static string Overwrite(string who, string id, string allow, string deny) => $"- {who} (ID: {id})\n    Allow: {allow}\n    Deny: {deny}";

        internal static string InThread(params string[] ids) => $"Thread members ({ids.Length}): {string.Join(", ", ids)}";

        internal static string InVoice(string channel, bool muted, bool deafened) => $"Voice: channel {channel}, server-muted: {muted}, server-deafened: {deafened}, ";

        internal static string OnStage(string channel, bool suppressed) => $"{InVoice(channel, muted: false, deafened: false)}self-muted: True, self-deafened: False, suppressed: {suppressed}";

        internal static Regex TagId(string name) => new($@"- {Regex.Escape(name)} \(ID: (\d+)\)", RegexOptions.None, TimeSpan.FromSeconds(1));

        [GeneratedRegex(@"\((\d+)\)\s*$")]
        private static partial Regex PermissionNumber();
    }
}
