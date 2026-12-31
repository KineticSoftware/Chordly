using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Chordly.Access;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

public partial class LiveSmokeTests
{
    /// <content>
    /// What docs/PERMISSIONS.md says each tool needs. The member bot calls a tool with exactly that but for one permission, which
    /// Discord must refuse and Chordly must name, and then with exactly that, which must work.
    /// </content>
    internal sealed partial class MemberSteps
    {
        private const Permissions View = Permissions.ViewChannel, History = Permissions.ReadMessageHistory, Send = Permissions.SendMessages;

        /// <summary>What an overwrite cannot hold when the test bot makes it: only an administrator may put Manage Roles in one.</summary>
        private const Permissions NotInOverwrites = Permissions.ManageRoles | Permissions.Administrator;

        /// <summary>What the test bot has in each channel. The steps never change that.</summary>
        private readonly Dictionary<string, Permissions> _heldByBot = [];

        /// <summary>What the role gives the member bot, or null when that is not certain. It is made with nothing.</summary>
        private Permissions? _held = 0;

        /// <summary>One call and what it takes.</summary>
        /// <param name="Tool">The tool.</param>
        /// <param name="Step">What is tried.</param>
        /// <param name="Where">The channel whose overwrite gives the permissions, or null for a role on the server.</param>
        /// <param name="Needs">Everything the call needs.</param>
        /// <param name="Without">The one of them it is tried without first.</param>
        private sealed record Need(string Tool, string Step, string? Where, Permissions Needs, Permissions Without);

        private async Task PermissionsAsync()
        {
            await HoldAsync(0);
            await GuardedAsync(_run, "send_message", "what messages need", MessagePermissionsAsync);
            await GuardedAsync(_run, "create_thread", "what threads need", ThreadPermissionsAsync);
            await GuardedAsync(_run, "save_channel", "what channels, invites and webhooks need", ChannelPermissionsAsync);
            await FreeAsync(_text, View);
            if (!_run.SkipsRoleEdit("get_server", "what the server's own settings, roles, events and bans need"))
            {
                await GuardedAsync(_run, "get_server", "what the server's own settings need", ServerPermissionsAsync);
            }

            await HoldAsync(0);
        }

        private async Task MessagePermissionsAsync()
        {
            var theirs = await PostAsync(stage.BotRest, _text, "from the other bot");
            await ReactAsync(stage.BotRest, theirs, "🎉");
            (string, object?)[] at = [("channelId", _text), ("messageId", theirs)];
            await NeedsAsync(new("get_channel", "one", _text, View, View), ["Type: TEXT"], ("channelId", _text));
            await NeedsAsync(new("add_reaction", "a new emoji", _text, View | History | Permissions.AddReactions, Permissions.AddReactions), ["Added reaction 🎈"], [.. at, ("emoji", "🎈")]);
            await OnlyAsync(new("add_reaction", "an emoji that is there, without Add Reactions", _text, View | History, 0), ["Added reaction 🎉"], [.. at, ("emoji", "🎉")]);
            await NeedsAsync(new("remove_reaction", "every one of an emoji", _text, View | History | Permissions.ManageMessages, Permissions.ManageMessages), ["Removed every 🎉"], [.. at, ("scope", "emoji"), ("emoji", "🎉")]);
            await OnlyAsync(new("read_messages", "the latest, without Read Message History", _text, View, 0), ["Retrieved 0 messages", "lacks Read Message History"], ("channelId", _text));
            await OnlyAsync(new("read_messages", "the latest", _text, View | History, 0), [theirs], ("channelId", _text));
            await NeedsAsync(new("read_messages", "one", _text, View | History, History), [theirs], at);
            await NeedsAsync(new("pin_message", "somebody else's", _text, View | History | Permissions.PinMessages, Permissions.PinMessages), ["Message pinned."], at);
            await WithoutAsync(new("pin_message", "somebody else's", _text, View | History | Permissions.PinMessages, History), at);
            await NeedsAsync(new("delete_message", "somebody else's", _text, View | Permissions.ManageMessages, Permissions.ManageMessages), ["Message deleted successfully."], at);

            var own = IdIn(await NeedsAsync(new("send_message", "text", _text, View | Send, Send), ["Message sent successfully"], ("channelId", _text), ("content", "from the member bot")), MessageId());
            await NeedsAsync(new("send_message", "an embed", _text, View | Send | Permissions.EmbedLinks, Permissions.EmbedLinks), ["Message sent successfully"], ("channelId", _text), ("embed", new { title = SentTitle, description = SentDescription }));
            var poll = IdIn(
                await NeedsAsync(new("send_message", "a poll", _text, View | Send | Permissions.SendPolls, Permissions.SendPolls), ["Message sent successfully"], ("channelId", _text), ("poll", new { question = "Does it work?", answers = new[] { "Yes", "No" } })),
                MessageId());
            if (own is not null)
            {
                await OnlyAsync(new("edit_message", "its own, with View Channels alone", _text, View, 0), ["Message edited successfully"], ("channelId", _text), ("messageId", own), ("content", EditedText));
                await OnlyAsync(new("delete_message", "its own, with View Channels alone", _text, View, 0), ["Message deleted successfully."], ("channelId", _text), ("messageId", own));
            }

            if (poll is not null)
            {
                await NeedsAsync(new("end_poll", "its own", _text, View | History, History), ["Poll ended."], ("channelId", _text), ("messageId", poll));
            }

            var news = await MakeChannelAsync("news", 5);
            var announced = await PostAsync(stage.BotRest, news, "news from the other bot");
            await NeedsAsync(
                new("publish_message", "somebody else's", news, View | History | Send | Permissions.ManageMessages, Permissions.ManageMessages), ["Message published"], ("channelId", news), ("messageId", announced));
            await FreeAsync(news, View);
            await NeedsAsync(
                new("follow_announcement_channel", "Manage Webhooks where the posts go", _text, View | Permissions.ManageWebhooks, Permissions.ManageWebhooks), ["is now followed in channel"],
                ("channelId", news), ("targetChannelId", _text));
        }

        private async Task ThreadPermissionsAsync()
        {
            const Permissions Speak = Permissions.SendMessagesInThreads, Manage = Permissions.ManageThreads;
            await NeedsAsync(
                new("create_thread", "public", _text, View | Permissions.CreatePublicThreads, Permissions.CreatePublicThreads), [Name + "-public"], ("channelId", _text), ("name", Name + "-public"));
            await NeedsAsync(
                new("create_thread", "private", _text, View | Permissions.CreatePrivateThreads, Permissions.CreatePrivateThreads), [Name + "-private"],
                ("channelId", _text), ("name", Name + "-private"), ("visibility", "private"));
            var forum = await MakeChannelAsync("forum", 15);
            await NeedsAsync(new("create_thread", "a forum post, without Create Public Threads", forum, View | Send, Send), [Name + "-post"], ("channelId", forum), ("name", Name + "-post"), ("content", "a post"));

            var theirs = await MakeThreadAsync(stage.BotRest, "theirs", isPrivate: false);
            await RawRest.SendEmptyAsync(stage.BotRest, HttpMethod.Delete, $"/channels/{theirs}/thread-members/@me", null, LiveStop.Token);
            await NeedsAsync(new("send_message", "in a thread, without Send Messages", _text, View | Speak, Speak), ["Message sent successfully"], ("channelId", theirs), ("content", "in the thread"));
            await NeedsAsync(new("add_thread_member", "somebody else", _text, View | Speak, Speak), [$"Added user {_bot}"], ("threadId", theirs), ("userId", _bot));
            await NeedsAsync(new("remove_thread_member", "somebody else", _text, View | Manage, Manage), [$"Removed user {_bot}"], ("threadId", theirs), ("userId", _bot));
            // Discord also wants the permission to write there. An edit that changes nothing is taken without it.
            // Not the name: Discord takes only two new names in ten minutes.
            await WithoutAsync(new("save_channel", "somebody else's thread, and cannot write in it", _text, View | Manage | Speak, Speak), ("channelId", theirs), ("slowmode", 5));
            await NeedsAsync(new("save_channel", "somebody else's thread", _text, View | Manage | Speak, Manage), [theirs], ("channelId", theirs), ("slowmode", 5));

            // Who started a thread may remove others from it only when it is private.
            await OnlyInAsync(_text, View | Speak | Permissions.CreatePublicThreads | Permissions.CreatePrivateThreads);
            var open = await MakeThreadAsync(stage.MemberRest, "own-open", isPrivate: false);
            var closed = await MakeThreadAsync(stage.MemberRest, "own-closed", isPrivate: true);
            foreach (var thread in (string[])[open, closed])
            {
                await RawRest.SendEmptyAsync(stage.MemberRest, HttpMethod.Put, $"/channels/{thread}/thread-members/{_bot}", null, LiveStop.Token);
            }

            await WithoutAsync(new("save_channel", "its own thread, and cannot write in it", _text, View | Manage | Speak, Speak), ("channelId", open), ("slowmode", 5));
            await WithoutAsync(new("remove_thread_member", "from a public thread it started", _text, View | Speak | Manage, Manage), ("threadId", open), ("userId", _bot));
            await OnlyAsync(new("remove_thread_member", "from a private thread it started, without Manage Threads", _text, View | Speak, 0), [$"Removed user {_bot}"], ("threadId", closed), ("userId", _bot));

            await RawRest.SendAsync(stage.BotRest, HttpMethod.Patch, $"/channels/{theirs}", new JsonObject { ["archived"] = true }, null, LiveStop.Token);
            await NeedsAsync(new("list_threads", "archived", _text, View | History, History), [theirs], ("channelId", _text), ("status", "archived"));
            await NeedsAsync(new("list_threads", "private and archived", _text, View | History | Manage, Manage), ["private"], ("channelId", _text), ("status", "private"));
            await NeedsAsync(new("delete_channel", "somebody else's thread", _text, View | Manage, Manage), ["Deleted THREAD channel"], ("channelId", theirs));
        }

        private async Task ChannelPermissionsAsync()
        {
            const Permissions Manage = Permissions.ManageChannels, Stage = View | Permissions.Connect | Manage | Permissions.MuteUsers | Permissions.MoveUsers;
            var own = IdIn(
                await NeedsAsync(
                    new("create_invite", "one", _text, View | Permissions.CreateInstantInvite, Permissions.CreateInstantInvite), ["discord.gg/"], ("channelId", _text), ("maxAge", 600), ("unique", true)),
                InviteCode());
            if (own is not null)
            {
                await OnlyAsync(new("edit_invite_targets", "of its own invite, without Manage Server", _text, View, 0), ["added 1 and removed 0 users"], ("inviteCode", own), ("addUserIds", _bot));
            }

            var theirs = (string)(await RawRest.SendAsync(stage.BotRest, HttpMethod.Post, $"/channels/{_text}/invites", new JsonObject { ["max_age"] = 600, ["unique"] = true }, null, LiveStop.Token))!["code"]!;
            await FreeAsync(_text, View);
            await NeedsAsync(new("edit_invite_targets", "of somebody else's invite", null, Permissions.ManageGuild, Permissions.ManageGuild), ["added 1 and removed 0 users"], ("inviteCode", theirs), ("addUserIds", _bot));
            await HoldAsync(0);
            await NeedsAsync(new("get_invites", "of a channel", _text, View | Manage, Manage), [theirs], ("channelId", _text));
            // Discord does not show one that is for some people only to this bot, so it has to be found in the server's list. It is new,
            // as Chordly remembers whose an invite is once it has seen it.
            var hidden = (string)(await RawRest.SendAsync(stage.BotRest, HttpMethod.Post, $"/channels/{_text}/invites", new JsonObject { ["max_age"] = 600, ["unique"] = true }, null, LiveStop.Token))!["code"]!;
            await RawRest.SendEmptyAsync(stage.BotRest, HttpMethod.Put, $"/invites/{hidden}/target-users/{_bot}", null, LiveStop.Token);
            await FreeAsync(_text, View);
            await NeedsAsync(new("delete_invite", "somebody else's that is for some people", null, Permissions.ManageGuild, Permissions.ManageGuild), ["Successfully deleted invite"], ("inviteCode", hidden));
            var open = (string)(await RawRest.SendAsync(stage.BotRest, HttpMethod.Post, $"/channels/{_text}/invites", new JsonObject { ["max_age"] = 600, ["unique"] = true }, null, LiveStop.Token))!["code"]!;
            await HoldAsync(0);
            await NeedsAsync(new("delete_invite", "somebody else's", _text, View | Manage, Manage), ["Successfully deleted invite"], ("inviteCode", open));

            await NeedsAsync(new("save_webhook", "new", _text, View | Permissions.ManageWebhooks, Permissions.ManageWebhooks), [Name + "-hook"], ("channelId", _text), ("name", Name + "-hook"));
            var spare = await MakeChannelAsync("spare", 0);
            if (await NeedsAsync(new("delete_channel", "one", spare, View | Manage, Manage), ["Deleted TEXT channel"], ("channelId", spare)) is not null)
            {
                _channels.Remove(spare);
            }

            var hall = await MakeChannelAsync("hall", 13);
            await NeedsAsync(new("set_stage_instance", "go live", hall, Stage, Permissions.MuteUsers), ["Started the stage"], ("channelId", hall), ("topic", "Live test"));
            await WithoutAsync(new("end_stage_instance", "end it", hall, Stage, Permissions.Connect), ("channelId", hall));
            await NeedsAsync(new("end_stage_instance", "end it", hall, Stage, Permissions.MoveUsers), ["Ended the stage"], ("channelId", hall));
        }

        /// <summary>The permissions of a role on the server. The text channel stays open to the member bot.</summary>
        private async Task ServerPermissionsAsync()
        {
            const Permissions Server = Permissions.ManageGuild, Roles = Permissions.ManageRoles;
            await NeedsAsync(new("get_audit_log", "latest", null, Permissions.ViewAuditLog, Permissions.ViewAuditLog), [" | "], ("limit", 1));
            await NeedsAsync(new("get_bans", "all", null, Permissions.BanUsers, Permissions.BanUsers), ["banned users"]);
            await OnlyAsync(new("get_bans", "with View Audit Log instead of Ban Members", null, Permissions.ViewAuditLog, 0), ["banned users"]);
            await NeedsAsync(new("get_invites", "of the server", null, Server, Server), ["active invites"]);
            await OnlyAsync(new("get_invites", "of the server, with View Audit Log instead of Manage Server", null, Permissions.ViewAuditLog, 0), ["active invites"]);
            await NeedsAsync(new("get_server", "widget", null, Server, Server), ["Widget:"], ("include", "widget"));
            await NeedsAsync(new("get_server", "join_requests", null, Server, Server), ["Join requests:"], ("include", "join_requests"));
            await NeedsAsync(new("get_server", "integrations", null, Server, Server), ["Integrations:"], ("include", "integrations"));
            await NeedsAsync(new("get_server", "prune_estimate", null, Server | Permissions.KickUsers, Permissions.KickUsers), ["Prune estimate:"], ("include", "prune_estimate"));
            await NeedsAsync(new("prune_members", "count only", null, Server | Permissions.KickUsers, Server), ["Dry run: "], ("days", 30), ("dryRun", true));
            await NeedsAsync(new("reorder_channels", "a channel", null, Permissions.ManageChannels, Permissions.ManageChannels), ["Moved 1 channels."], ("moves", new[] { new { channelId = _text, position = 0 } }));
            await NeedsAsync(new("edit_member", "roles, of itself", null, Roles, Roles), ["gave roles " + LowRole], ("userId", _member), ("addRoleIds", _low));
            await HoldRoleAsync(_low, held: false);
            await NeedsAsync(
                new("set_channel_permissions", "of a role", null, Roles, Roles), [$"Set the overwrite of role {_low}"],
                ("channelId", _text), ("targetType", "role"), ("targetId", _low), ("allowPermissions", "VIEW_CHANNEL"));
            if (IdIn(await NeedsAsync(new("save_role", "new", null, Roles, Roles), [Name + "-made"], ("name", Name + "-made"))) is { } made)
            {
                _roles.Add(made);
            }

            var rule = IdIn(await NeedsAsync(
                new("save_automod_rule", "with a timeout", null, Server | Permissions.ModerateUsers, Permissions.ModerateUsers), [Name + "-timeout"],
                ("name", Name + "-timeout"), ("triggerType", "keyword"), ("keywords", new[] { Blocked }), ("blockMessage", true), ("timeoutSeconds", 60), ("enabled", false)));
            if (rule is not null)
            {
                await DeleteAsync($"/guilds/{_guild}/auto-moderation/rules/{rule}");
            }

            await EventPermissionsAsync();
            await BanPermissionsAsync();
        }

        /// <summary>The member bot bans the ban target, which is in no server, and never anybody else.</summary>
        private async Task BanPermissionsAsync()
        {
            const Permissions Ban = Permissions.BanUsers;
            if (_bans.SafeTarget is not { } target)
            {
                return; // the report says so already
            }

            try
            {
                await NeedsAsync(new("ban_member", "one user", null, Ban, Ban), [$"Banned user {target}"], ("userId", target));
                await NeedsAsync(new("unban_member", "one user", null, Ban, Ban), [$"Unbanned user {target}"], ("userId", target));
                if (_bans.Nobody is { } nobody)
                {
                    await NeedsAsync(new("ban_member", "several users", null, Ban | Permissions.ManageGuild, Permissions.ManageGuild), ["Banned 1 of 2 users"], ("userIds", $"{target},{nobody}"));
                }
            }
            finally
            {
                await _bans.LiftAllAsync();
            }
        }

        private async Task EventPermissionsAsync()
        {
            var start = DateTimeOffset.UtcNow.AddDays(3);
            var body = new JsonObject
            {
                ["name"] = Name + "-event",
                ["privacy_level"] = 2,
                ["entity_type"] = 3,
                ["entity_metadata"] = new JsonObject { ["location"] = "Nowhere" },
                ["scheduled_start_time"] = start.ToString("O", CultureInfo.InvariantCulture),
                ["scheduled_end_time"] = start.AddHours(1).ToString("O", CultureInfo.InvariantCulture),
            };
            var id = (string)(await RawRest.SendAsync(stage.BotRest, HttpMethod.Post, $"/guilds/{_guild}/scheduled-events", body, null, LiveStop.Token))!["id"]!;
            try
            {
                await NeedsAsync(
                    new("save_event", "somebody else's", null, Permissions.CreateEvents | Permissions.ManageEvents, Permissions.ManageEvents), [Name + "-event-edited"], ("eventId", id), ("name", Name + "-event-edited"));
            }
            finally
            {
                await DeleteAsync($"/guilds/{_guild}/scheduled-events/{id}");
            }
        }

        /// <summary>A voice channel's status line, which takes Manage Channels as well from who is not in the channel.</summary>
        private async Task StatusFromOutsideAsync(string channel)
        {
            const Permissions Status = View | Permissions.Connect | Permissions.SetVoiceChannelStatus;
            await NeedsAsync(
                new("save_channel", "voice status, from outside the channel", channel, Status | Permissions.ManageChannels, Permissions.ManageChannels), ["Updated voice channel"],
                ("channelId", channel), ("voiceStatus", "Live test"));
            await NeedsAsync(
                new("save_channel", "a voice channel, which takes Connect as well", channel, View | Permissions.Connect | Permissions.ManageChannels, Permissions.Connect), ["Updated voice channel"],
                ("channelId", channel), ("userLimit", 5));
            await FreeAsync(channel, View | Permissions.Connect);
        }

        /// <summary>What the member bot needs to change voice while it is in the second channel.</summary>
        private async Task VoicePermissionsAsync(string first, string second)
        {
            await NeedsAsync(
                new("save_channel", "voice status, in the channel", second, View | Permissions.Connect | Permissions.SetVoiceChannelStatus, Permissions.SetVoiceChannelStatus), ["Updated voice channel"],
                ("channelId", second), ("voiceStatus", "Live test"));
            await FreeAsync(second, View | Permissions.Connect);
            if (_run.SkipsRoleEdit("edit_member", "what muting, deafening and moving need"))
            {
                return;
            }

            await NeedsAsync(new("edit_member", "mute, of itself", null, Permissions.MuteUsers, Permissions.MuteUsers), ["server-muted"], ("userId", _member), ("mute", true));
            await NeedsAsync(new("edit_member", "deafen, of itself", null, Permissions.DeafenUsers, Permissions.DeafenUsers), ["server-deafened"], ("userId", _member), ("deafen", true));
            await NeedsAsync(new("edit_member", "move, of itself", null, Permissions.MoveUsers, Permissions.MoveUsers), ["moved to voice channel"], ("userId", _member), ("voiceChannelId", first));
            await HoldAsync(0);
            await UnmuteAsync();
        }

        /// <summary>Request to Speak lets a member raise its hand; to speak without being asked it takes Mute Members.</summary>
        private async Task StagePermissionsAsync(string hall)
        {
            const Permissions Audience = View | Permissions.Connect | Permissions.RequestToSpeak;
            await NeedsAsync(
                new("edit_voice_state", "let itself speak", hall, Audience | Permissions.MuteUsers, Permissions.MuteUsers), ["The bot is now allowed to speak on stage channel"], ("channelId", hall), ("suppress", false));
        }

        /// <summary>Makes a call without one of the permissions it needs, and then with all of them.</summary>
        /// <param name="need">The call.</param>
        /// <param name="expected">The texts the answer must hold.</param>
        /// <param name="arguments">The tool's arguments.</param>
        /// <returns>The answer, or null when it was not as expected.</returns>
        private async Task<string?> NeedsAsync(Need need, string[] expected, params (string Name, object? Value)[] arguments)
        {
            if (need.Where is null && _run.SkipsRoleEdit(need.Tool, need.Step + ", without and with " + Label(need.Without)))
            {
                return null;
            }

            await WithoutAsync(need, arguments);
            return await OnlyAsync(need with { Step = need.Step + ", with " + Label(need.Without) }, expected, arguments);
        }

        /// <summary>Makes a call with nothing but the permissions it needs.</summary>
        /// <param name="need">The call.</param>
        /// <param name="expected">The texts the answer must hold.</param>
        /// <param name="arguments">The tool's arguments.</param>
        /// <returns>The answer, or null when it was not as expected.</returns>
        private async Task<string?> OnlyAsync(Need need, string[] expected, params (string Name, object? Value)[] arguments)
        {
            await GiveAsync(need.Where, need.Needs);
            return await _byMember.ShowsAsync(need.Tool, need.Step, expected, arguments);
        }

        /// <summary>Makes a call without one of the permissions it needs.</summary>
        /// <param name="need">The call.</param>
        /// <param name="arguments">The tool's arguments.</param>
        private async Task WithoutAsync(Need need, params (string Name, object? Value)[] arguments)
        {
            var label = Label(need.Without);
            if ((await GiveAsync(need.Where, need.Needs & ~need.Without) & need.Without) != 0)
            {
                _run.Skip(need.Tool, $"{need.Step}, without {label}: every member of the test server has that permission");
                return;
            }

            await _byMember.LacksPermissionAsync(need.Tool, $"{need.Step}, without {label}", $"the member bot was not given {label}.", label, arguments);
        }

        private static string Label(Permissions permission) => string.Join(", ", PermissionCatalog.Labels(permission));

        private Task<Permissions> GiveAsync(string? channel, Permissions permissions) => channel is null ? HoldAsync(permissions) : OnlyInAsync(channel, permissions);

        /// <summary>
        /// Leaves the member bot these permissions in a channel and none of the others the test bot has there. An overwrite for a
        /// member counts last, so the server's own roles do not matter.
        /// </summary>
        /// <param name="channel">ID of the channel.</param>
        /// <param name="permissions">The permissions.</param>
        /// <returns>What Discord says the member bot has there.</returns>
        private async Task<Permissions> OnlyInAsync(string channel, Permissions permissions)
        {
            if (!_heldByBot.TryGetValue(channel, out var held))
            {
                _heldByBot[channel] = held = await InChannelAsync(channel, _bot) & ~NotInOverwrites;
            }

            await OverwriteAsync(channel, permissions, held & ~permissions);
            return await SettledAsync(() => InChannelAsync(channel, _member), held, permissions);
        }

        /// <summary>Gives the member bot some permissions in a channel and takes none away.</summary>
        /// <param name="channel">ID of the channel.</param>
        /// <param name="permissions">The permissions.</param>
        private Task FreeAsync(string channel, Permissions permissions = 0) => OverwriteAsync(channel, permissions, 0);

        /// <summary>Sets the member bot's overwrite, or removes it when there is nothing in it.</summary>
        private async Task OverwriteAsync(string channel, Permissions allow, Permissions deny)
        {
            if ((allow | deny) != 0)
            {
                var body = new JsonObject { ["type"] = 1, ["allow"] = Number(allow), ["deny"] = Number(deny) };
                await RawRest.SendAsync(stage.BotRest, HttpMethod.Put, $"/channels/{channel}/permissions/{_member}", body, null, LiveStop.Token);
                return;
            }

            try
            {
                await RawRest.SendEmptyAsync(stage.BotRest, HttpMethod.Delete, $"/channels/{channel}/permissions/{_member}", null, LiveStop.Token);
            }
            catch (RestException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                // There was none.
            }
        }

        /// <summary>Gives the member bot some permissions on the server, through a role of the run's own.</summary>
        /// <param name="permissions">The permissions. Never Administrator.</param>
        /// <returns>What Discord says the member bot has on the server.</returns>
        private async Task<Permissions> HoldAsync(Permissions permissions)
        {
            if ((permissions & Permissions.Administrator) != 0)
            {
                throw new InvalidOperationException("The member bot is never given Administrator.");
            }

            // Discord counts the edits of a day, so one that changes nothing is not made.
            if (permissions != _held)
            {
                _held = null;
                await RawRest.SendAsync(stage.BotRest, HttpMethod.Patch, $"/guilds/{_guild}/roles/{_grant}", new JsonObject { ["permissions"] = Number(permissions) }, null, CancellationToken.None);
                _held = permissions;
            }

            return await SettledAsync(ReadAsync, ~(Permissions)0, permissions | _everyone);

            async Task<Permissions> ReadAsync()
                => Read(await RawRest.GetAsync(stage.BotRest, $"/guilds/{_guild}/permissions/member/{_member}", CancellationToken.None));
        }

        /// <summary>Asks until Discord counts the permissions that were just set.</summary>
        /// <param name="read">Reads what Discord counts.</param>
        /// <param name="among">The permissions to look at.</param>
        /// <param name="wanted">Those of them that must be there.</param>
        /// <returns>What Discord counts at the end.</returns>
        private async Task<Permissions> SettledAsync(Func<Task<Permissions>> read, Permissions among, Permissions wanted)
        {
            Permissions counted = 0;
            await SoonAsync(async () => ((counted = await read()) & among) == (wanted & among));
            return counted;
        }

        private async Task<Permissions> InChannelAsync(string channel, string user)
            => Read(await RawRest.GetAsync(stage.BotRest, $"/channels/{channel}/permissions/member/{user}", LiveStop.Token, "?implicit=false"));

        private static Permissions Read(JsonNode? answer) => (Permissions)ulong.Parse((string)answer!["permissions"]!, CultureInfo.InvariantCulture);

        private static string Number(Permissions permissions) => ((ulong)permissions).ToString(CultureInfo.InvariantCulture);
    }
}
