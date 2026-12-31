using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chordly.Access;
using Chordly.Common;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

public partial class LiveSmokeTests
{
    /// <summary>
    /// What takes a second account: bans, what is done to a member, two people's reactions, and every refusal for want of a
    /// permission. Two more bots stand in for people (see <see cref="LiveAccounts"/>).
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="bot">ID of the test bot.</param>
    private static async Task CoverMembersAsync(LiveRun run, string bot)
    {
        var accounts = LiveAccounts.Current;
        if (AccountsProblem(accounts, bot, Environment.GetEnvironmentVariable) is { } problem)
        {
            run.Fail("edit_member", "find the other two bots", problem);
            return;
        }

        var inActions = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        MissingBot(run, inActions, "ban_member", LiveAccounts.BanVariable, accounts.BanTarget);
        MissingBot(run, inActions, "edit_member", LiveAccounts.MemberVariable, accounts.Member);

        await GuardedAsync(run, "edit_member", "start the member bot", () => CoverWithAsync(run, bot, accounts));
    }

    /// <summary>What is wrong with the other two bots. They must be none of the test bots, also of those that are not running.</summary>
    /// <param name="accounts">The other two bots.</param>
    /// <param name="bot">ID of the bot that is running.</param>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The problem, or null.</returns>
    internal static string? AccountsProblem(LiveAccounts accounts, string bot, Func<string, string?> environment)
        => accounts.Problem([bot, .. LiveBotPool.Ids(environment)]);

    private static async Task CoverWithAsync(LiveRun run, string bot, LiveAccounts accounts)
    {
        var pause = TimeSpan.FromMilliseconds(400);
        using var rest = run.Bot.CreateClient();
        var listener = run.Bot.Token;
        if (accounts.MemberToken is not { } token || accounts.Member is not { } member)
        {
            await new BanSteps(run, run.TestBot(pause), rest, bot, accounts.BanTarget).RunAsync();
            return;
        }

        using var asMember = LiveBot.CreateClient(token);
        await using var client = await run.StartMemberAsync(token);
        await new MemberSteps(new MemberStage
        {
            Run = run,
            Pause = pause,
            Bot = bot,
            Member = member,
            BanTarget = accounts.BanTarget,
            BotRest = rest,
            MemberRest = asMember,
            ByBot = run.TestBot(pause),
            ByMember = new LiveActor(run, client, pause),
            JoinVoiceAsync = () => LiveVoice.ConnectAsync(new LiveVoice.Gateways(LiveVoice.Intents), token, run.ServerId),
            ListenAsync = () => run.Gateway.ConnectAsync(() => LivePresence.ConnectAsync(new LiveVoice.Gateways(LivePresence.Intents), listener)),
            AppearAsync = async (status, text) => await run.StartMemberAsync(
                token, ("CHORDLY_PRESENCE_ENABLED", "true"), ("CHORDLY_PRESENCE_STATUS", status), ("CHORDLY_PRESENCE_ACTIVITY", text)),
            DoctorAsync = groups => run.DoctorAsync(token, ("CHORDLY_TOOL_GROUPS", groups)),
        }).RunAsync();
    }

    /// <summary>Says that a bot is not there. A developer's own server may lack it; the one the workflow uses may not.</summary>
    /// <param name="run">The run.</param>
    /// <param name="inActions">Whether this is the workflow.</param>
    /// <param name="tool">The first tool that goes without its checks.</param>
    /// <param name="variable">The variable that names the bot.</param>
    /// <param name="value">What was read from it, or null.</param>
    internal static void MissingBot(LiveRun run, bool inActions, string tool, string variable, string? value)
    {
        if (value is not null)
        {
            return;
        }

        var why = $"{variable} is not set, or is not what it should be; see docs/LIVE-TEST-FIXTURES.md";
        if (inActions)
        {
            run.Fail(tool, "find the other two bots", why);
        }
        else
        {
            run.Skip(tool, why);
        }
    }

    /// <summary>What the steps with the member bot work with. A rehearsal gives them a made-up server.</summary>
    internal sealed record MemberStage
    {
        /// <summary>Keeps the report.</summary>
        public required LiveRun Run { get; init; }

        /// <summary>The measure of every wait.</summary>
        public required TimeSpan Pause { get; init; }

        /// <summary>ID of the test bot.</summary>
        public required string Bot { get; init; }

        /// <summary>ID of the member bot.</summary>
        public required string Member { get; init; }

        /// <summary>ID of the ban target, or null.</summary>
        public required string? BanTarget { get; init; }

        /// <summary>Discord itself, as the test bot.</summary>
        public required RestClient BotRest { get; init; }

        /// <summary>Discord itself, as the member bot.</summary>
        public required RestClient MemberRest { get; init; }

        /// <summary>Chordly, as the test bot.</summary>
        public required LiveActor ByBot { get; init; }

        /// <summary>Chordly, as the member bot.</summary>
        public required LiveActor ByMember { get; init; }

        /// <summary>Connects the member bot, so that it can join a voice channel.</summary>
        public required Func<Task<LiveVoice>> JoinVoiceAsync { get; init; }

        /// <summary>Lets the test bot hear how others are shown.</summary>
        public required Func<Task<LivePresence>> ListenAsync { get; init; }

        /// <summary>Starts Chordly as the member bot with a status and a custom status text, until the result is disposed of.</summary>
        public required Func<string, string, Task<IAsyncDisposable>> AppearAsync { get; init; }

        /// <summary>Runs the doctor as the member bot, for the given tool groups or for all.</summary>
        public required Func<string?, Task<(int Code, string Text)>> DoctorAsync { get; init; }
    }

    /// <summary>The reason given for the audit log; none of its last words is ASCII, which the header it travels in cannot hold as it is.</summary>
    internal const string MembersReason = "Live test with a second bot: grüße, 日本";

    /// <summary>Runs some steps and keeps a failed line when something other than a tool goes wrong, so that the rest still happens.</summary>
    /// <param name="run">The run.</param>
    /// <param name="tool">The tool the steps are about.</param>
    /// <param name="what">What they do.</param>
    /// <param name="steps">The steps.</param>
    private static async Task GuardedAsync(LiveRun run, string tool, string what, Func<Task> steps)
    {
        try
        {
            await steps();
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e) || e is JsonException or McpException or IOException or TimeoutException
            or InvalidOperationException or System.Net.WebSockets.WebSocketException)
        {
            run.Fail(tool, what, e is RestException { Error: { } error } ? $"{error.Message} (Discord error {error.Code})" : e.Message);
        }
    }

    /// <summary>Bans and invite lists, with a bot that is in no server.</summary>
    /// <param name="run">The run.</param>
    /// <param name="byBot">Chordly, as the test bot.</param>
    /// <param name="rest">Discord itself, as the test bot.</param>
    /// <param name="bot">ID of the test bot.</param>
    /// <param name="target">ID of the ban target, or null.</param>
    internal sealed class BanSteps(LiveRun run, LiveActor byBot, RestClient rest, string bot, string? target)
    {
        /// <summary>ID of the ban target once it is certain that it is a bot outside the server, or null.</summary>
        public string? SafeTarget { get; private set; }

        /// <summary>An ID that nobody has, once that is certain, or null.</summary>
        public string? Nobody { get; private set; }

        /// <summary>Bans the ban target, reads the ban, lifts it, and does the same for a list of users.</summary>
        public async Task RunAsync()
        {
            if (target is null)
            {
                return;
            }

            await GuardedAsync(run, "ban_member", "check that the ban target is a bot outside the server", async () =>
            {
                var problem = await ProblemAsync(target);
                run.Check("ban_member", "the ban target is a bot outside the server", problem is null, problem ?? string.Empty);
                SafeTarget = problem is null ? target : null;
            });
            if (SafeTarget is null)
            {
                return; // nobody is banned unless it is certain who that is
            }

            await LiftAllAsync();
            try
            {
                await GuardedAsync(run, "ban_member", "one user", OneAsync);
                await GuardedAsync(run, "ban_member", "several users", SeveralAsync);
            }
            finally
            {
                await LiftAllAsync();
            }
        }

        /// <summary>Lifts every ban the run can have made, also when it was cancelled.</summary>
        public async Task LiftAllAsync()
        {
            if (SafeTarget is { } banned)
            {
                await LiftAsync(banned);
                await LiftAsync(NoSuchId);
            }
        }

        /// <summary>Why a user must not be banned, or null: it is a member, or it is not a bot.</summary>
        /// <param name="user">ID of the user.</param>
        /// <returns>What is wrong, or null.</returns>
        private async Task<string?> ProblemAsync(string user)
        {
            if (await IsMemberAsync(rest, run.ServerId, user))
            {
                return $"{LiveAccounts.BanVariable} names a member of the test server. Nobody was banned.";
            }

            var account = await RawRest.GetAsync(rest, $"/users/{user}", LiveStop.Token);
            return (bool?)account?["bot"] == true ? null : $"{LiveAccounts.BanVariable} does not name a bot. Nobody was banned.";
        }

        private async Task OneAsync()
        {
            var id = $"(ID: {target})";
            await byBot.ShowsAsync("get_members", "somebody who is not a member", ["Not a member of this server. Account: ", id, ", bot"], ("userId", target));
            await byBot.ShowsAsync("get_bans", "of a user who is not banned", [$"User {target} is not banned."], ("userId", target));
            await byBot.RefusedAsync("unban_member", "a user who is not banned", "there is no ban to lift.", ["Discord error 10026"], ("userId", target));

            await byBot.ShowsAsync(
                "ban_member", "one user, with a reason", [$"Banned user {target} from the server and deleted their messages from the last 3600 seconds"],
                ("userId", target), ("deleteMessageSeconds", 3600), ("reason", MembersReason));
            await byBot.ShowsAsync("get_bans", "of a banned user", [$"{id} is banned. Reason: {MembersReason}"], ("userId", target));
            await byBot.ShowsAsync("get_bans", "all", [" banned users:", $"{id} | Reason: {MembersReason}"]);
            await byBot.ShowsAsync("get_bans", "no more than one", ["Retrieved 1 banned users:"], ("limit", 1));
            await byBot.ShowsSoonAsync("get_audit_log", "why a user was banned", [$"target {target}", MembersReason], ("actionType", "GuildUserBanAdd"), ("targetId", target), ("limit", 1));

            await byBot.ShowsAsync("unban_member", "with a reason", [$"Unbanned user {target}"], ("userId", target), ("reason", MembersReason));
            await byBot.SoonAsync("get_bans", "all, after the ban was lifted", [], [id]);
            await byBot.ShowsAsync("get_bans", "of a user whose ban was lifted", [$"User {target} is not banned."], ("userId", target));
            await byBot.ShowsSoonAsync("get_audit_log", "why the ban was lifted", [$"target {target}", MembersReason], ("actionType", "GuildUserBanRemove"), ("targetId", target), ("limit", 1));
        }

        /// <summary>The tool takes two users or more, and there is only one to ban, so the other is an ID that is nobody.</summary>
        private async Task SeveralAsync()
        {
            await byBot.RefusedAsync("ban_member", "a list of one user", "a list needs two users, and userId is for one.", ["userIds must name 2 to 200 different users"], ("userIds", target));
            if (await ExistsAsync(NoSuchId))
            {
                run.Skip("ban_member", "the ID that should be nobody has an account now, so no list of users was banned");
                return;
            }

            Nobody = NoSuchId;
            await byBot.ShowsAsync("ban_member", "a list with a user who does not exist", ["Banned 1 of 2 users", $"Could not ban: {NoSuchId}"], ("userIds", $"{target},{NoSuchId}"), ("reason", MembersReason));
            await byBot.ShowsAsync("get_bans", "of a user banned in a list", [$"(ID: {target}) is banned. Reason: {MembersReason}"], ("userId", target));
            await byBot.ShowsAsync("unban_member", "after the list", [$"Unbanned user {target}"], ("userId", target));
        }

        /// <summary>Each way to change who may use an invite, with bots that exist.</summary>
        /// <param name="channel">The channel the invite is for.</param>
        /// <param name="member">ID of the member bot.</param>
        public async Task InviteListAsync(string channel, string member)
        {
            // Who is named first in the list is Discord's choice, so each is looked for on its own.
            var code = IdIn(await byBot.ShowsAsync("create_invite", "for one user", [$"Only usable by: {bot}"], ("channelId", channel), ("maxAge", 600), ("unique", true), ("targetUserIds", bot)), InviteCode());
            if (code is null)
            {
                return;
            }

            try
            {
                var third = target ?? NoSuchId;
                await ListAsync("of a new invite", [bot], [member]);
                await ChangeAsync("add one user", "added 1 and removed 0 users", ("addUserIds", member));
                await ListAsync("after one was added", [bot, member], []);
                await ChangeAsync("remove one user", "added 0 and removed 1 users", ("removeUserIds", bot));
                await ListAsync("after one was removed", [member], [bot]);
                if (target is not null)
                {
                    await ChangeAsync("add two users", "added 2 and removed 0 users", ("addUserIds", $"{bot},{third}"));
                    await ListAsync("after two were added", [bot, member, third], []);
                    await ChangeAsync("remove two users", "added 0 and removed 2 users", ("removeUserIds", $"{bot},{member}"));
                    await ListAsync("after two were removed", [third], [bot, member]);
                }

                await byBot.ShowsAsync("edit_invite_targets", "replace the list", ["is now restricted to 2 users."], ("inviteCode", code), ("replaceUserIds", $"{bot},{member}"));
                await ListAsync("after it was replaced", [bot, member], target is null ? [] : [third]);
            }
            finally
            {
                await RawRest.SendEmptyAsync(rest, HttpMethod.Delete, $"/invites/{code}", null, CancellationToken.None);
            }

            Task ChangeAsync(string step, string expected, (string, object?) users)
                => byBot.SoonAsync("edit_invite_targets", step, [expected], [], ("inviteCode", code), users);

            Task ListAsync(string step, string[] named, string[] others)
                => byBot.SoonAsync("get_invites", "who may use it, " + step, ["Only usable by: ", .. named], others, ("inviteCode", code), ("withTargetUsers", true));
        }

        private async Task<bool> ExistsAsync(string user)
        {
            try
            {
                await RawRest.GetAsync(rest, $"/users/{user}", LiveStop.Token);
                return true;
            }
            catch (RestException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                return false;
            }
        }

        /// <summary>Lifts a ban, also when the run was cancelled. That there is none is fine.</summary>
        private Task LiftAsync(string user) => GuardedAsync(run, "unban_member", "lift a ban that was left", async () =>
        {
            try
            {
                await RawRest.SendEmptyAsync(rest, HttpMethod.Delete, $"/guilds/{run.ServerId}/bans/{user}", null, CancellationToken.None);
            }
            catch (RestException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                // Not banned.
            }
        });
    }

    /// <summary>Whether a user is in the server.</summary>
    /// <param name="rest">A client for a bot in the server.</param>
    /// <param name="guild">ID of the server.</param>
    /// <param name="user">ID of the user.</param>
    /// <returns>True when Discord finds the member.</returns>
    private static async Task<bool> IsMemberAsync(RestClient rest, string guild, string user)
    {
        try
        {
            await RawRest.GetAsync(rest, $"/guilds/{guild}/members/{user}", LiveStop.Token);
            return true;
        }
        catch (RestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    /// <summary>
    /// What is done to the member bot, and what it may do itself. It is never kicked or banned: only a person can add it again.
    /// Whatever is changed about it is put back, at the end and before the start.
    /// </summary>
    /// <param name="stage">What the steps work with.</param>
    internal sealed partial class MemberSteps(MemberStage stage)
    {
        private const string Name = Prefix + "-members", LowRole = Name + "-low", GrantRole = Name + "-grant", HighRole = Name + "-high";

        private const string Nick = Prefix + " Zoë 日本";

        private const string Blocked = "chordlymemberblocked";

        private readonly LiveRun _run = stage.Run;
        private readonly string _guild = stage.Run.ServerId, _bot = stage.Bot, _member = stage.Member;
        private readonly LiveActor _byBot = stage.ByBot, _byMember = stage.ByMember;
        private readonly BanSteps _bans = new(stage.Run, stage.ByBot, stage.BotRest, stage.Bot, stage.BanTarget);
        private readonly List<string> _channels = [], _roles = [];

        private Permissions _everyone;

        private string _category = string.Empty, _text = string.Empty, _low = string.Empty, _grant = string.Empty, _high = string.Empty;

        /// <summary>Runs every step, one group after the other.</summary>
        public async Task RunAsync()
        {
            await _bans.RunAsync();

            var there = false;
            await GuardedAsync(_run, "edit_member", "find the member bot", async () =>
            {
                there = await IsMemberAsync(stage.BotRest, _guild, _member);
                _run.Check("edit_member", "the member bot is in the server", there, "The member bot is not in the test server. A person has to add it; see docs/LIVE-TEST-FIXTURES.md.");
            });
            if (!there)
            {
                return;
            }

            await ResetAsync();
            try
            {
                await GuardedAsync(_run, "save_channel", "make what the steps with a second bot need", PrepareAsync);
                if (_grant.Length == 0)
                {
                    return; // the failed line is in the report
                }

                await GuardedAsync(_run, "edit_member", "roles, nickname, timeout and verification", EditsAsync);
                await GuardedAsync(_run, "edit_member", "the role hierarchy", HierarchyAsync);
                await GuardedAsync(_run, "set_channel_permissions", "for a member", OverwritesAsync);
                await GuardedAsync(_run, "add_thread_member", "another member", ThreadsAsync);
                await GuardedAsync(_run, "remove_reaction", "of two users", ReactionsAsync);
                await GuardedAsync(_run, "edit_invite_targets", "who may use an invite", () => _bans.InviteListAsync(_text, _member));
                await GuardedAsync(_run, "edit_member", "in voice and stage channels", VoiceAsync);
                await GuardedAsync(_run, "get_permissions", "what each tool needs", PermissionsAsync);
                await GuardedAsync(_run, "get_bot_identity", "the doctor", DoctorAsync);
                await GuardedAsync(_run, "get_bot_identity", "the status it is shown with", () => _run.Turns.TakeAsync(LiveTurns.Connection, PresenceAsync));
                await GuardedAsync(_run, "save_automod_rule", "a rule that acts", AutoModAsync);
            }
            finally
            {
                await ResetAsync();
                await RemoveAsync();
            }
        }

        /// <summary>
        /// Puts the member bot back to how it was added: no nickname, no timeout, no verification bypass and none of the run's
        /// roles. It also runs after a cancel, and first of all, because a run that was killed may have left something.
        /// </summary>
        private Task ResetAsync() => GuardedAsync(_run, "edit_member", "put the member bot back", async () =>
        {
            var member = await RawRest.GetAsync(stage.BotRest, $"/guilds/{_guild}/members/{_member}", CancellationToken.None);
            var flags = (int?)member?["flags"] ?? 0;
            await RawRest.SendAsync(
                stage.BotRest,
                HttpMethod.Patch,
                $"/guilds/{_guild}/members/{_member}",
                new JsonObject { ["nick"] = null, ["communication_disabled_until"] = null, ["flags"] = flags & ~(int)GuildUserFlags.BypassesVerification },
                null,
                CancellationToken.None);
            var held = member?["roles"]?.AsArray().Select(role => (string?)role).ToHashSet() ?? [];
            foreach (var role in (await RawRest.GetAsync(stage.BotRest, $"/guilds/{_guild}/roles", CancellationToken.None))!.AsArray())
            {
                if (held.Contains((string?)role!["id"]) && ((string)role["name"]!).StartsWith(Prefix, StringComparison.Ordinal))
                {
                    await HoldRoleAsync((string)role["id"]!, held: false);
                }
            }
        });

        private async Task PrepareAsync()
        {
            _category = await MakeChannelAsync("category", 4);
            _text = await MakeChannelAsync("text", 0);

            // Discord puts a new role at the bottom, so the highest is made first.
            _high = await MakeRoleAsync(HighRole);
            var grant = await MakeRoleAsync(GrantRole);
            _low = await MakeRoleAsync(LowRole);
            await HoldRoleAsync(grant, held: true);
            var roles = (await RawRest.GetAsync(stage.BotRest, $"/guilds/{_guild}/roles", LiveStop.Token))!.AsArray();
            _everyone = (Permissions)ulong.Parse((string)roles.First(role => (string?)role!["id"] == _guild)!["permissions"]!, CultureInfo.InvariantCulture);
            _grant = grant;
        }

        private async Task RemoveAsync()
        {
            // The category last, so that what is in it does not move out of it first.
            foreach (var channel in Enumerable.Reverse(_channels).ToList())
            {
                await GuardedAsync(_run, "delete_channel", "a channel of the steps with a second bot", () => DeleteAsync($"/channels/{channel}"));
            }

            foreach (var role in _roles)
            {
                await GuardedAsync(_run, "delete_role", "a role of the steps with a second bot", () => DeleteAsync($"/guilds/{_guild}/roles/{role}"));
            }
        }

        private async Task EditsAsync()
        {
            await _byBot.ShowsAsync("edit_member", "give somebody a role", ["gave roles " + LowRole], ("userId", _member), ("addRoleIds", _low), ("reason", MembersReason));
            await _byBot.ShowsAsync("get_members", "the role that was given", ["Role IDs: ", _low], ("userId", _member));
            await _byBot.ShowsSoonAsync("get_audit_log", "why the role was given", [$"target {_member}", MembersReason], ("actionType", "GuildUserRoleUpdate"), ("targetId", _member), ("limit", 1));
            await _byBot.ShowsAsync("edit_member", "take the role away", ["removed roles " + LowRole], ("userId", _member), ("removeRoleIds", _low));
            await _byBot.SoonAsync("get_members", "the role that was taken away", ["Role IDs: "], [_low], ("userId", _member));

            await _byBot.ShowsAsync("edit_member", "somebody's nickname", [$"nickname set to '{Nick}'"], ("userId", _member), ("nickname", Nick), ("reason", MembersReason));
            await _byBot.ShowsAsync("get_members", "the new nickname", ["Nickname: " + Nick], ("userId", _member));
            await _byBot.ShowsSoonAsync("get_audit_log", "why the nickname was changed", [$"target {_member}", MembersReason], ("actionType", "GuildUserUpdate"), ("targetId", _member), ("limit", 1));
            await _byBot.ShowsAsync("edit_member", "reset the nickname", ["nickname reset"], ("userId", _member), ("nickname", string.Empty));
            await _byBot.ShowsAsync("get_members", "without a nickname", ["Nickname: none"], ("userId", _member));

            await OnlyInAsync(_text, Permissions.ViewChannel | Permissions.SendMessages);
            await _byBot.ShowsAsync("edit_member", "time somebody out", ["timed out until 20"], ("userId", _member), ("timeoutMinutes", 5), ("reason", MembersReason));
            await _byBot.ShowsAsync("get_members", "somebody timed out", ["Timed out until: 20"], ("userId", _member));
            var refused = await PostAsMemberAsync(_text, "during a timeout");
            _run.Check("edit_member", "who is timed out cannot post", refused.Error == 50013, $"Discord should refuse the message with error 50013, and answered {refused.Error?.ToString(CultureInfo.InvariantCulture) ?? "with the message"}.");
            await _byBot.ShowsAsync("edit_member", "lift the timeout", ["timeout removed"], ("userId", _member), ("timeoutMinutes", 0));
            await _byBot.ShowsAsync("get_members", "after the timeout", ["Timed out until: no"], ("userId", _member));
            var posted = await PostAsMemberAsync(_text, "after a timeout");
            _run.Check("edit_member", "who is no longer timed out can post", posted.Error is null, $"Discord refused the message with error {posted.Error}.");

            await _byBot.ShowsAsync("edit_member", "let somebody bypass verification", ["set to bypass verification"], ("userId", _member), ("bypassVerification", true));
            await _byBot.ShowsAsync("get_members", "somebody who bypasses verification", ["Member flags: ", nameof(GuildUserFlags.BypassesVerification)], ("userId", _member));
            await _byBot.ShowsAsync("edit_member", "no longer bypass verification", ["no longer bypasses verification"], ("userId", _member), ("bypassVerification", false));
            await _byBot.SoonAsync("get_members", "nobody bypasses verification", ["Member flags: "], [nameof(GuildUserFlags.BypassesVerification)], ("userId", _member));
        }

        /// <summary>
        /// A bot can only act on roles and members below its highest role. The test bot cannot lift the member bot above itself, so
        /// it is shown from the other side: the member bot gets the permissions and a role between two others.
        /// </summary>
        private async Task HierarchyAsync()
        {
            const string Why = "the role or member is not below the bot's highest role.";
            await _byBot.ShowsAsync(
                "reorder_roles", "three roles", [LowRole, GrantRole, HighRole],
                ("moves", new[] { new { roleId = _low, position = 1 }, new { roleId = _grant, position = 2 }, new { roleId = _high, position = 3 } }));
            var ordered = await RoleOrderAsync();
            var placed = ordered.IndexOf(_low) < ordered.IndexOf(_grant) && ordered.IndexOf(_grant) < ordered.IndexOf(_high);
            _run.Check("reorder_roles", "the three roles are in the order asked for", placed, "The roles are not in the order asked for, so the role hierarchy was not checked.");
            if (!placed)
            {
                return;
            }

            if (_run.SkipsRoleEdit("edit_member", "the role hierarchy"))
            {
                return;
            }

            await HoldAsync(Permissions.ManageNicknames | Permissions.ManageRoles);
            await _byMember.ShowsAsync("edit_member", "give itself a role below its own", ["gave roles " + LowRole], ("userId", _member), ("addRoleIds", _low));
            await _byMember.ShowsAsync("edit_member", "take that role away", ["removed roles " + LowRole], ("userId", _member), ("removeRoleIds", _low));
            await _byMember.LacksPermissionAsync("edit_member", "give itself a role above its own", Why, "Manage Roles", ("userId", _member), ("addRoleIds", _high));
            await _byMember.ShowsAsync("save_role", "edit a role below its own", [LowRole], ("roleId", _low), ("mentionable", true));
            await _byMember.LacksPermissionAsync("save_role", "edit a role above its own", Why, "Manage Roles", ("roleId", _high), ("mentionable", true));

            var nick = (string?)(await RawRest.GetAsync(stage.BotRest, $"/guilds/{_guild}/members/{_bot}", LiveStop.Token))?["nick"];
            if (!await _byMember.LacksPermissionAsync("edit_member", "the nickname of a member above it", Why, "Manage Nicknames", ("userId", _bot), ("nickname", Prefix)))
            {
                await RawRest.SendAsync(stage.BotRest, HttpMethod.Patch, $"/guilds/{_guild}/members/@me", new JsonObject { ["nick"] = nick }, null, CancellationToken.None);
            }

            await HoldAsync(0);
        }

        private async Task OverwritesAsync()
        {
            await FreeAsync(_text);
            (string, object?)[] who = [("channelId", _text), ("targetType", "member"), ("targetId", _member)];
            await _byBot.ShowsAsync("set_channel_permissions", "hide a channel from a member", [$"Set the overwrite of member {_member}", "Deny: View Channels"], [.. who, ("denyPermissions", "VIEW_CHANNEL"), ("reason", MembersReason)]);
            await _byBot.ShowsAsync("get_channel", "with a member's overwrite", [$"- Member (ID: {_member})", "Deny: View Channels"], ("channelId", _text));
            await _byBot.ShowsSoonAsync("get_audit_log", "why the overwrite was made", [MembersReason], ("actionType", "ChannelOverwriteCreate"), ("targetId", _text), ("limit", 1));
            var hidden = await ErrorAsync(() => RawRest.GetAsync(stage.MemberRest, $"/channels/{_text}", LiveStop.Token));
            _run.Check("set_channel_permissions", "the member cannot see the channel", hidden == 50001, $"Discord should answer the member with error 50001, and answered {hidden?.ToString(CultureInfo.InvariantCulture) ?? "with the channel"}.");

            await _byBot.ShowsAsync("set_channel_permissions", "show the channel to the member", [$"Set the overwrite of member {_member}", "Allow: View Channels"], [.. who, ("allowPermissions", "VIEW_CHANNEL")]);
            var seen = await ErrorAsync(() => RawRest.GetAsync(stage.MemberRest, $"/channels/{_text}", LiveStop.Token));
            _run.Check("set_channel_permissions", "the member sees the channel", seen is null, $"Discord answered the member with error {seen}.");
            await _byBot.ShowsAsync("get_permissions", "of a member in a channel", [$"Effective permissions of member {_member}", "View Channels"], ("memberId", _member), ("channelId", _text));

            await _byBot.ShowsAsync("remove_channel_permissions", "for a member", [$"Deleted the member overwrite of {_member}"], [.. who, ("reason", MembersReason)]);
            await _byBot.SoonAsync("get_channel", "without the member's overwrite", ["Type: TEXT"], [_member], ("channelId", _text));
        }

        private async Task ThreadsAsync()
        {
            await OnlyInAsync(_text, Permissions.ViewChannel | Permissions.ReadMessageHistory | Permissions.SendMessagesInThreads);
            var open = await MakeThreadAsync(stage.BotRest, "open", isPrivate: false);
            await _byBot.ShowsAsync("add_thread_member", "somebody else", [$"Added user {_member} to thread"], ("threadId", open), ("userId", _member));
            await _byBot.ShowsSoonAsync("get_channel", "a thread with two members", ["Thread members (2): ", _member, _bot], ("channelId", open));
            await _byBot.ShowsAsync("remove_thread_member", "somebody else", [$"Removed user {_member} from thread"], ("threadId", open), ("userId", _member));
            await _byBot.SoonAsync("get_channel", "a thread somebody was removed from", ["Thread members (1): ", _bot], [_member], ("channelId", open));
            await RawRest.SendEmptyAsync(stage.MemberRest, HttpMethod.Put, $"/channels/{open}/thread-members/@me", null, LiveStop.Token);
            await _byBot.ShowsSoonAsync("get_channel", "a thread somebody joined", ["Thread members (2): ", _member, _bot], ("channelId", open));

            var closed = await MakeThreadAsync(stage.BotRest, "closed", isPrivate: true);
            var before = await ErrorAsync(() => RawRest.GetAsync(stage.MemberRest, $"/channels/{closed}", LiveStop.Token));
            await _byBot.ShowsAsync("add_thread_member", "somebody else, to a private thread", [$"Added user {_member} to thread"], ("threadId", closed), ("userId", _member));
            var after = await ErrorAsync(() => RawRest.GetAsync(stage.MemberRest, $"/channels/{closed}", LiveStop.Token));
            _run.Check(
                "add_thread_member", "a private thread is open to who was added", before is not null && after is null,
                before is null ? "The member could read the thread before it was added." : $"Discord answered the member with error {after} after it was added.");
        }

        private async Task ReactionsAsync()
        {
            await OnlyInAsync(_text, Permissions.ViewChannel | Permissions.ReadMessageHistory | Permissions.AddReactions);
            var message = await PostAsync(stage.BotRest, _text, "for two to react to");
            foreach (var emoji in (string[])["👍", "🎉"])
            {
                await ReactAsync(stage.BotRest, message, emoji);
                await ReactAsync(stage.MemberRest, message, emoji);
            }

            (string, object?)[] where = [("channelId", _text), ("messageId", message)];
            await _byBot.ShowsAsync("get_reactions", "of two users", ["Retrieved 2 ", $"(ID: {_bot})", $"(ID: {_member})"], [.. where, ("emoji", "👍")]);
            await _byBot.ShowsAsync("remove_reaction", "somebody else's", [$"Removed 👍 by user {_member}"], [.. where, ("scope", "user"), ("userId", _member), ("emoji", "👍")]);
            await _byBot.SoonAsync("get_reactions", "after somebody else's was removed", ["Retrieved 1 ", $"(ID: {_bot})"], [_member], [.. where, ("emoji", "👍")]);

            await ReactAsync(stage.MemberRest, message, "👍");
            await _byBot.ShowsAsync("remove_reaction", "one emoji, of two users", ["Removed every 👍 reaction"], [.. where, ("scope", "emoji"), ("emoji", "👍")]);
            await _byBot.ShowsSoonAsync("get_reactions", "of the removed emoji", ["Nobody reacted with 👍"], [.. where, ("emoji", "👍")]);
            await _byBot.ShowsAsync("get_reactions", "of the other emoji", ["Retrieved 2 "], [.. where, ("emoji", "🎉")]);

            await ReactAsync(stage.MemberRest, message, "👍");
            await _byBot.ShowsAsync("remove_reaction", "all, of two users", ["Removed all reactions"], [.. where, ("scope", "all")]);
            await _byBot.ShowsSoonAsync("get_reactions", "after all were removed", ["Nobody reacted with 🎉"], [.. where, ("emoji", "🎉")]);
            await _byBot.ShowsSoonAsync("get_reactions", "after all were removed, the member's own", ["Nobody reacted with 👍"], [.. where, ("emoji", "👍")]);
        }

        private async Task VoiceAsync()
        {
            const Permissions Listen = Permissions.ViewChannel | Permissions.Connect;
            var first = await MakeChannelAsync("voice", 2);
            var second = await MakeChannelAsync("voice-2", 2);
            var hall = await MakeChannelAsync("stage", 13);
            foreach (var channel in (string[])[first, second, hall])
            {
                await FreeAsync(channel, Listen);
            }

            (string, object?)[] state = [("userId", _member), ("includeVoiceState", true)];
            await _byBot.RefusedAsync("edit_member", "mute somebody who is not in voice", "only a member in a voice channel can be muted.", ["Discord error 40032", "The user is not connected to a voice channel."], ("userId", _member), ("mute", true));
            await StatusFromOutsideAsync(first);

            await using var voice = await stage.JoinVoiceAsync();
            try
            {
                await voice.JoinAsync(first);
                if (await _byBot.ShowsSoonAsync("get_members", "somebody in a voice channel", [$"Voice: channel {first}, "], state) is null)
                {
                    return; // nothing below can work
                }

                await UnmuteAsync(); // a run that was killed may have left it muted
                await _byBot.ShowsAsync("edit_member", "mute somebody", ["server-muted"], ("userId", _member), ("mute", true), ("reason", MembersReason));
                await _byBot.ShowsSoonAsync("get_members", "somebody muted", ["server-muted: True, server-deafened: False"], state);
                await _byBot.ShowsSoonAsync("get_audit_log", "why somebody was muted", [$"target {_member}", MembersReason], ("actionType", "GuildUserUpdate"), ("targetId", _member), ("limit", 1));
                await _byBot.ShowsAsync("edit_member", "deafen and unmute in one call", ["server-unmuted", "server-deafened"], ("userId", _member), ("mute", false), ("deafen", true));
                await _byBot.ShowsSoonAsync("get_members", "somebody deafened", ["server-muted: False, server-deafened: True"], state);
                await _byBot.ShowsAsync("edit_member", "undeafen somebody", ["server-undeafened"], ("userId", _member), ("deafen", false));
                await _byBot.ShowsSoonAsync("get_members", "somebody undeafened", ["server-muted: False, server-deafened: False"], state);
                await _byBot.ShowsAsync("edit_member", "move somebody", [$"moved to voice channel {second}"], ("userId", _member), ("voiceChannelId", second), ("reason", MembersReason));
                await _byBot.ShowsSoonAsync("get_members", "somebody who was moved", [$"Voice: channel {second}, "], state);

                await VoicePermissionsAsync(first, second);

                await _byBot.ShowsAsync("edit_member", "disconnect somebody", ["disconnected from voice"], ("userId", _member), ("voiceChannelId", string.Empty));
                await _byBot.ShowsSoonAsync("get_members", "somebody who was disconnected", ["Voice: not in a voice channel"], state);

                await voice.JoinAsync(hall);
                if (await _byBot.ShowsSoonAsync("get_members", "somebody in the audience", [$"Voice: channel {hall}, ", "suppressed: True"], state) is null)
                {
                    return;
                }

                await _byBot.ShowsAsync("edit_voice_state", "let somebody speak", [$"User {_member} is now allowed to speak on stage channel"], ("channelId", hall), ("userId", _member), ("suppress", false));
                await _byBot.ShowsSoonAsync("get_members", "somebody who may speak", ["suppressed: False"], state);
                await _byBot.ShowsAsync("edit_voice_state", "back to the audience", [$"User {_member} is now in the audience"], ("channelId", hall), ("userId", _member), ("suppress", true));
                await _byBot.ShowsSoonAsync("get_members", "somebody back in the audience", ["suppressed: True"], state);

                await StagePermissionsAsync(hall);
            }
            finally
            {
                await UnmuteAsync();
            }
        }

        /// <summary>Takes a server mute and deafen off the member bot. Discord can only do that while it is in voice.</summary>
        private Task UnmuteAsync() => GuardedAsync(_run, "edit_member", "unmute the member bot", async () =>
        {
            try
            {
                await RawRest.SendAsync(
                    stage.BotRest, HttpMethod.Patch, $"/guilds/{_guild}/members/{_member}", new JsonObject { ["mute"] = false, ["deaf"] = false }, null, CancellationToken.None);
            }
            catch (RestException e) when (e.Error?.Code == 40032)
            {
                // It is in no voice channel. The next run does this once it has joined.
            }
        });

        /// <summary>What the doctor says to a bot with no role, with what it needs, with a part of it, and during a timeout.</summary>
        private async Task DoctorAsync()
        {
            const string Group = "Webhooks";
            const Permissions Needed = Permissions.ViewChannel | Permissions.ManageWebhooks;
            await HoldRoleAsync(_grant, held: false);
            await DiagnoseAsync(
                "a bot with no role", null, 1,
                "  PROBLEM  Permission missing: Manage Roles. Needed by ",
                "  PROBLEM  Role position: the bot has no role of its own");
            await HoldRoleAsync(_grant, held: true);
            if (_run.SkipsRoleEdit("get_bot_identity", "--doctor, a bot with a role"))
            {
                return;
            }

            await HoldAsync(Needed);
            var tools = PermissionCatalog.All.Count(tool => tool.Group == Group);
            await DiagnoseAsync("a bot with what its tools need", Group, 0, string.Create(CultureInfo.InvariantCulture, $"  ok       Permissions: every one the {tools} offered tool(s) always need."), "Result: 0 problem(s)");
            await HoldAsync(Permissions.ViewChannel);
            await DiagnoseAsync("a bot without one permission", Group, 1, "  PROBLEM  Permission missing: Manage Webhooks. Needed by delete_webhook", "Result: 1 problem(s)");

            await HoldAsync(Needed);
            await TimeOutAsync(TimeSpan.FromMinutes(5));
            await DiagnoseAsync("a bot that is timed out", Group, 1, "  PROBLEM  The bot is timed out until 20", "so it can only view channels and read message history.", "Result: 1 problem(s)");
            await TimeOutAsync(null);
            await HoldAsync(0);

            // What it writes names the server, so only what is missing is said.
            async Task DiagnoseAsync(string step, string? groups, int code, params string[] expected)
            {
                var (ended, text) = await stage.DoctorAsync(groups);
                var missing = LiveRun.Missing(text, expected);
                _run.Check(
                    "get_bot_identity", "--doctor, " + step, missing is null && ended == code,
                    missing is null ? $"It ended with code {ended} instead of {code}." : $"Its answer does not hold \"{missing}\". The answer is left out, because it names the server.");
            }
        }

        /// <summary>The status and custom status of CHORDLY_PRESENCE_ENABLED, as another bot sees them.</summary>
        private async Task PresenceAsync()
        {
            const string Text = "Live test: Zoë 日本";
            var patience = stage.Pause * 75;
            var was = await LivePresence.SwitchAsync(stage.BotRest, on: true);
            try
            {
                await using var listener = await ListenAsync();
                await using (await stage.AppearAsync("idle", Text))
                {
                    var shown = await listener.HearsAsync(_member, UserStatusType.Idle, Text, patience);
                    _run.Check("get_bot_identity", "the status and text of CHORDLY_PRESENCE_*", shown, "The member bot was not shown as idle with the text it was started with.");
                }

                var gone = await listener.HearsAsync(_member, UserStatusType.Offline, null, patience);
                _run.Check("get_bot_identity", "offline once the server has stopped", gone, "The member bot was not shown as offline.");
            }
            finally
            {
                await LivePresence.SwitchAsync(stage.BotRest, was);

                // The gateway can be a little behind this too, and the next connection is not to be ended by it.
                await Task.Delay(stage.Pause * 8, CancellationToken.None);
            }

            // The gateway can be a little behind the change of the intent.
            async Task<LivePresence> ListenAsync()
            {
                for (var tries = 1; ; tries++)
                {
                    try
                    {
                        return await stage.ListenAsync();
                    }
                    catch (Exception e) when (tries < 3 && e is TimeoutException or System.Net.WebSockets.WebSocketException)
                    {
                        await Task.Delay(stage.Pause * 10, LiveStop.Token);
                    }
                }
            }
        }

        /// <summary>
        /// A rule that blocks a message, reports it and times its author out. Discord applies its rules to people only and lets a bot's
        /// message through, so no run can see one act; that needs a person who may not manage the server.
        /// </summary>
        private async Task AutoModAsync()
        {
            var alerts = await MakeChannelAsync("alerts", 0);
            await OnlyInAsync(_text, Permissions.ViewChannel | Permissions.SendMessages);
            var rule = IdIn(await _byBot.ShowsAsync(
                "save_automod_rule", "a rule with every kind of action", ["Created auto moderation rule: ", Name + "-rule"],
                ("name", Name + "-rule"), ("triggerType", "keyword"), ("keywords", new[] { Blocked }), ("blockMessage", true), ("blockMessageText", "Blocked by the live test"),
                ("alertChannelId", alerts), ("timeoutSeconds", 60), ("enabled", true)));
            if (rule is null)
            {
                return;
            }

            try
            {
                var posted = await PostAsMemberAsync(_text, $"a {Blocked} word");
                _run.Check("save_automod_rule", "a bot's message is let through", posted.Error is null, $"Discord refused it with error {posted.Error}, so rules act on bots now: check that the message is blocked, reported and its author timed out.");
            }
            finally
            {
                await GuardedAsync(_run, "delete_automod_rule", "the rule with every kind of action", () => DeleteAsync($"/guilds/{_guild}/auto-moderation/rules/{rule}"));
                await TimeOutAsync(null);
            }
        }

        /// <summary>Asks again for a while.</summary>
        /// <param name="done">Whether it is as it should be.</param>
        /// <returns>Whether it ever was.</returns>
        private async Task<bool> SoonAsync(Func<Task<bool>> done)
        {
            LivePatience patience = new(10, stage.Pause * 5);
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

        private Task<JsonNode?> TimeOutAsync(TimeSpan? time) => RawRest.SendAsync(
            stage.BotRest,
            HttpMethod.Patch,
            $"/guilds/{_guild}/members/{_member}",
            new JsonObject { ["communication_disabled_until"] = time is { } length ? DateTimeOffset.UtcNow.Add(length).ToString("O", CultureInfo.InvariantCulture) : null },
            null,
            CancellationToken.None);

        /// <summary>The server's roles, lowest first. Of two in one position the older is the higher.</summary>
        private async Task<List<string>> RoleOrderAsync()
        {
            var roles = (await RawRest.GetAsync(stage.BotRest, $"/guilds/{_guild}/roles", LiveStop.Token))!.AsArray();
            return [.. roles.OrderBy(role => (int)role!["position"]!).ThenByDescending(role => ulong.Parse((string)role!["id"]!, CultureInfo.InvariantCulture)).Select(role => (string)role!["id"]!)];
        }

        private async Task<string> MakeChannelAsync(string name, int type)
        {
            var body = new JsonObject { ["name"] = $"{Name}-{name}", ["type"] = type };
            if (_category.Length > 0)
            {
                body["parent_id"] = _category;
            }

            var id = (string)(await RawRest.SendAsync(stage.BotRest, HttpMethod.Post, $"/guilds/{_guild}/channels", body, null, LiveStop.Token))!["id"]!;
            _channels.Add(id);
            return id;
        }

        private async Task<string> MakeRoleAsync(string name)
        {
            var body = new JsonObject { ["name"] = name, ["permissions"] = "0" };
            var id = (string)(await RawRest.SendAsync(stage.BotRest, HttpMethod.Post, $"/guilds/{_guild}/roles", body, null, LiveStop.Token))!["id"]!;
            _roles.Add(id);
            return id;
        }

        /// <summary>Starts a thread in the text channel. A private one is type 12, and a public one 11.</summary>
        private async Task<string> MakeThreadAsync(RestClient by, string name, bool isPrivate)
        {
            var body = new JsonObject { ["name"] = $"{Name}-{name}", ["type"] = isPrivate ? 12 : 11, ["auto_archive_duration"] = 60 };
            return (string)(await RawRest.SendAsync(by, HttpMethod.Post, $"/channels/{_text}/threads", body, null, LiveStop.Token))!["id"]!;
        }

        private static async Task<string> PostAsync(RestClient by, string channel, string content)
            => (string)(await RawRest.SendAsync(by, HttpMethod.Post, $"/channels/{channel}/messages", new JsonObject { ["content"] = content }, null, LiveStop.Token))!["id"]!;

        /// <summary>Posts as the member bot, or gets the error Discord refuses it with.</summary>
        private async Task<(string? Message, int? Error)> PostAsMemberAsync(string channel, string content)
        {
            string? message = null;
            var error = await ErrorAsync(async () => message = await PostAsync(stage.MemberRest, channel, content));
            return (message, error);
        }

        /// <summary>The code Discord refuses a request with, or null when it does not.</summary>
        private static async Task<int?> ErrorAsync(Func<Task> request)
        {
            try
            {
                await request();
                return null;
            }
            catch (RestException e)
            {
                return e.Error?.Code ?? (int)e.StatusCode;
            }
        }

        private Task ReactAsync(RestClient by, string message, string emoji)
            => by.AddMessageReactionAsync(ulong.Parse(_text, CultureInfo.InvariantCulture), ulong.Parse(message, CultureInfo.InvariantCulture), new ReactionEmojiProperties(emoji), cancellationToken: LiveStop.Token);

        private Task HoldRoleAsync(string role, bool held)
            => RawRest.SendEmptyAsync(stage.BotRest, held ? HttpMethod.Put : HttpMethod.Delete, $"/guilds/{_guild}/members/{_member}/roles/{role}", null, CancellationToken.None);

        private Task DeleteAsync(FormattableString route) => RawRest.SendEmptyAsync(stage.BotRest, HttpMethod.Delete, route, null, CancellationToken.None);
    }
}
