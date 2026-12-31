using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The steps about members, roles, auto moderation, the audit log, the server's own settings, templates, webhooks and
/// monetization. The settings are changed for real on the test server, each read first and put back at the end.
/// </summary>
public partial class LiveSmokeTests
{
    private const string ServerPrefix = Prefix + "-server";

    /// <summary>
    /// A reason for the audit log with letters outside ASCII, which have to be escaped to fit in a header. The number makes it this
    /// run's own, as the log also holds what earlier runs did.
    /// </summary>
    internal static readonly string LiveReason = "Live test: Prüfung – проверка 鍵 🔑 " + DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>A word for auto moderation rules that nobody writes.</summary>
    private const string Nonsense = "chordlylivenonsense";

    /// <summary>A small public picture on Discord's own CDN, for arguments that take an address.</summary>
    private const string PictureUrl = "https://cdn.discordapp.com/embed/avatars/1.png";

    private const string ViewAndSend = "3072", ViewOnly = "1024";

    /// <summary>All the steps, one after the other, against whatever Discord the run and the client reach. For a rehearsal, which uses no network.</summary>
    /// <param name="run">The run.</param>
    /// <param name="bot">ID of the bot.</param>
    /// <param name="server">ID of the server.</param>
    /// <param name="rest">A client for the same bot, for what no tool shows.</param>
    /// <param name="limits">What Discord said of its limits, or null.</param>
    /// <param name="patience">How long a request may take that no tool makes, or null for the usual time.</param>
    internal static async Task ServerStepsAsync(LiveRun run, string bot, string server, RestClient rest, LiveLimits? limits = null, TimeSpan? patience = null)
    {
        var scene = new ServerScene(run, rest, bot, ulong.Parse(server, CultureInfo.InvariantCulture), Download: false, limits) { Patience = patience ?? TimeSpan.FromMinutes(1) };
        var things = await CoverServerFirstAsync(scene);
        var log = await CoverServerBesideAsync(scene, things);
        await CoverServerAloneAsync(scene, things);
        await CoverServerLastAsync(scene, things, log);
    }

    /// <summary>
    /// The steps that go by the order of the server's roles or the number of its channels, or that change the bot's nickname: no
    /// other step may do any of that meanwhile. It also makes what the later steps use.
    /// </summary>
    private static async Task<ServerThings> CoverServerFirstAsync(ServerScene scene)
    {
        var (run, bot) = (scene.Run, scene.Bot);
        var upper = await RolesAsync(scene);
        if (upper is not null)
        {
            await BotAsMemberAsync(scene, upper);
        }

        await run.ShowsAsync("get_bans", "one user who is not banned", [$"User {bot} is not banned."], ("userId", bot));
        await run.ShowsAsync("get_monetization", "entitlements, filtered", ["No entitlements found."], ("what", "entitlements"), ("userId", bot), ("guildId", scene.Server), ("skuIds", NoSuchId), ("excludeEnded", true), ("limit", 5));

        var category = IdIn(await run.CallAsync("save_channel", "category for the server steps", ("name", ServerPrefix), ("type", "category")));
        var text = await ChannelAsync("text");
        var other = await ChannelAsync("text", "-other");
        var voice = await ChannelAsync("voice");
        var forum = IdIn(await run.CallAsync(
            "save_channel", "forum for the server steps", ("name", ServerPrefix + "-forum"), ("type", "forum"), ("categoryId", category), ("availableTags", new[] { new { name = "Live" } })));
        if (upper is not null)
        {
            await SectionsAsync(scene, upper);
            await run.ShowsAsync(
                "prune_members", "count only, with a role", ["Dry run: ", "inactive for 30 days or more would be removed (including members with only 1 given role(s)). Nothing was removed."],
                ("days", 30), ("includeRoleIds", upper));
            await run.PreviewAsync("prune_members", "remove, with a role", ("days", 30), ("dryRun", false), ("includeRoleIds", upper), ("reason", LiveReason));
        }

        return new ServerThings(upper, category, text, other, voice, forum, await ReadSettingsAsync(scene));

        async Task<string?> ChannelAsync(string type, string suffix = "")
            => IdIn(await run.CallAsync("save_channel", $"{type}{suffix} channel for the server steps", ("name", $"{ServerPrefix}-{type}{suffix}"), ("type", type), ("categoryId", category)));
    }

    /// <summary>The rules, webhooks and settings. Other steps read some of them meanwhile and make a rule of their own, and none checks what these steps change.</summary>
    /// <returns>What the audit log is asked about later.</returns>
    private static async Task<ServerLog> CoverServerBesideAsync(ServerScene scene, ServerThings things)
    {
        var (upper, _, text, other, voice, forum, _) = things;
        string? rule = null;
        if (upper is not null && text is not null && other is not null)
        {
            rule = await AutoModerationAsync(scene, upper, text, other);
        }

        var hook = text is null || other is null ? null : await WebhooksAsync(scene, text, other, forum);
        if (text is not null && other is not null && voice is not null)
        {
            await WithSettingsAsync(scene, things, async settings =>
            {
                await PlainSettingsAsync(scene, settings);
                await ChannelSettingsAsync(scene, text, other, voice);
                await RulesChannelAsync(scene, settings, text, other);
                await PictureSettingsAsync(scene, settings);
                await WidgetAsync(scene, settings, text);
                await WelcomeScreenAsync(scene, settings, text, other);
                await OnboardingAsync(scene, settings, text);
            });
        }

        return new ServerLog(rule, hook);
    }

    /// <summary>
    /// Templates and pauses. Every channel and role that is made or changed leaves a template behind the server, and a pause stops
    /// invites, so nothing else may do either meanwhile.
    /// </summary>
    private static async Task CoverServerAloneAsync(ServerScene scene, ServerThings things)
    {
        if (things.Upper is { } upper)
        {
            await TemplatesAsync(scene, upper);
        }

        await WithSettingsAsync(scene, things, _ => PausesAsync(scene));
    }

    /// <summary>The audit log of all of this, the total of the role, which Discord seldom tells, and the end of what was made.</summary>
    private static async Task CoverServerLastAsync(ServerScene scene, ServerThings things, ServerLog log)
    {
        var run = scene.Run;
        if (things.Upper is { } upper)
        {
            await AuditLogAsync(scene, upper, log.Rule, log.Hook);
            await RoleTotalsAsync(scene, upper);
            await run.RemoveAsync("delete_role", "a role the bot has", ("roleId", upper), ("reason", LiveReason));
            await run.LacksAsync("list_roles", "without the deleted role", [upper]);
            await run.ShowsSoonAsync("get_audit_log", "a deleted role, with its reason", ["| RoleDelete | target " + upper, "| reason: " + LiveReason], ("actionType", "role_delete"), ("targetId", upper), ("limit", 1));
        }

        foreach (var channel in (string?[])[things.Text, things.Other, things.Voice, things.Forum, things.Category])
        {
            if (channel is not null)
            {
                await run.RemoveAsync("delete_channel", "a channel of the server steps", ("channelId", channel));
            }
        }
    }

    /// <summary>What the first server steps make for the later ones. What could not be made is null, and is in the report.</summary>
    /// <param name="Upper">A role, which the bot has.</param>
    /// <param name="Category">The category of the channels.</param>
    /// <param name="Text">A text channel.</param>
    /// <param name="Other">Another text channel.</param>
    /// <param name="Voice">A voice channel.</param>
    /// <param name="Forum">A forum.</param>
    /// <param name="Settings">The server's settings as they were before any step.</param>
    private sealed record ServerThings(string? Upper, string? Category, string? Text, string? Other, string? Voice, string? Forum, LiveServerSettings? Settings);

    /// <summary>What was made and deleted, for the audit log.</summary>
    /// <param name="Rule">ID of an auto moderation rule, or null.</param>
    /// <param name="Hook">ID of a webhook, or null.</param>
    private readonly record struct ServerLog(string? Rule, string? Hook);

    /// <summary>What the steps share.</summary>
    /// <param name="Run">The run.</param>
    /// <param name="Rest">A client for the test bot.</param>
    /// <param name="Bot">ID of the bot.</param>
    /// <param name="Guild">ID of the server.</param>
    /// <param name="Download">Whether Chordly may fetch a picture from an address.</param>
    /// <param name="Limits">What Discord said of its limits, or null when nobody listens.</param>
    private sealed record ServerScene(LiveRun Run, RestClient Rest, string Bot, ulong Guild, bool Download, LiveLimits? Limits = null)
    {
        /// <summary>How long a request may take that is made here, not by a tool. Some of Discord's limits last for hours, and the client library would wait for them.</summary>
        public TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(1);

        /// <summary>ID of the server as text.</summary>
        public string Server => Guild.ToString(CultureInfo.InvariantCulture);

        /// <summary>Asks Discord for something without a tool.</summary>
        /// <param name="route">The route.</param>
        /// <returns>The request, not yet made.</returns>
        public Func<Task<JsonNode?>> Get(FormattableString route) => async () =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(LiveStop.Token);
            limit.CancelAfter(Patience);
            return await RawRest.GetAsync(Rest, route, limit.Token);
        };

        /// <summary>One of the server's roles, as Discord has it. No tool shows whether a role is hoisted or mentionable later on.</summary>
        /// <param name="id">ID of the role.</param>
        /// <returns>The request, not yet made.</returns>
        public Func<Task<JsonNode?>> Role(string id) => Get($"/guilds/{Guild}/roles/{id}");
    }

    /// <summary>Roles: what is set, what is read, their order, and what is refused. The one that is left is taken away at the end.</summary>
    /// <returns>ID of a role that is left for the other steps, or null.</returns>
    private static async Task<string?> RolesAsync(ServerScene scene)
    {
        var run = scene.Run;
        var upper = IdIn(await run.ShowsAsync(
            "save_role", "new, with every plain setting", ["Color: #5865F2\nHoisted: True\nMentionable: True\nPermissions: " + ViewAndSend],
            ("name", ServerPrefix + "-upper"), ("color", 0x5865F2), ("hoist", true), ("mentionable", true), ("permissionNames", "VIEW_CHANNEL,SEND_MESSAGES"), ("reason", LiveReason)));
        var lower = IdIn(await run.ShowsAsync(
            "save_role", "new, permissions as a number and a name", ["Color: None\nHoisted: False\nMentionable: False\nPermissions: " + ViewAndSend],
            ("name", ServerPrefix + "-lower"), ("permissions", ViewOnly), ("permissionNames", "SEND_MESSAGES")));
        if (upper is null || lower is null)
        {
            return upper;
        }

        await run.LeftBehindAsync("save_role", "the new role", scene.Role(upper), ("name", ServerPrefix + "-upper"), ("hoist", "true"), ("mentionable", "true"), ("permissions", ViewAndSend));
        if (!run.SkipsRoleEdit("save_role", "edits of a new role"))
        {
            await EditRoleAsync(scene, upper);
        }

        await RoleOrderAsync(scene, upper, lower);
        await RoleRefusalsAsync(scene, lower);
        await run.RemoveAsync("delete_role", "the lower role", ("roleId", lower));
        await run.LacksAsync("list_roles", "without the lower role", [lower]);
        return upper;
    }

    /// <summary>Edits every plain setting of a role, and then one alone.</summary>
    private static async Task EditRoleAsync(ServerScene scene, string upper)
    {
        var run = scene.Run;
        await run.ShowsAsync(
            "save_role", "edit every plain setting", ["Color: #57F287\nHoisted: False\nMentionable: False\nPermissions: " + ViewOnly],
            ("roleId", upper), ("name", ServerPrefix + "-edited"), ("color", 0x57F287), ("hoist", false), ("mentionable", false), ("permissions", ViewOnly), ("reason", LiveReason));
        await run.LeftBehindAsync(
            "save_role", "the edited role", scene.Role(upper), ("name", ServerPrefix + "-edited"), ("hoist", "false"), ("mentionable", "false"), ("permissions", ViewOnly), ("colors.primary_color", "5763719"));
        await run.ShowsAsync("save_role", "edit one setting", ["Color: #57F287\nHoisted: False\nMentionable: True\nPermissions: " + ViewOnly], ("roleId", upper), ("mentionable", true));
    }

    /// <summary>The order of two roles both ways round, and that the bot can place none at or above its own.</summary>
    private static async Task RoleOrderAsync(ServerScene scene, string upper, string lower)
    {
        var run = scene.Run;
        var roles = await run.AskDiscordAsync("reorder_roles", "the roles as they are", scene.Get($"/guilds/{scene.Guild}/roles"));
        var top = await TopRoleAsync(scene, roles);
        if (top is null)
        {
            return;
        }

        await run.ShowsAsync("list_roles", "a role's colour, position and permissions", [ListedRole(LiveJson.WithId(roles, upper))]);
        var highest = int.Parse(LiveJson.Text(top, "position")!, CultureInfo.InvariantCulture);
        if (highest < 3)
        {
            // Two different positions above @everyone and below the bot are needed to tell an order.
            run.Skip("reorder_roles", $"the bot's highest role is at position {highest}, so two roles cannot be ordered below it; give the bot a higher role");
        }
        else
        {
            foreach (var (first, second) in new[] { (upper, lower), (lower, upper) })
            {
                await run.CallAsync("reorder_roles", "two roles", ("moves", new[] { new { roleId = first, position = 2 }, new { roleId = second, position = 1 } }), ("reason", LiveReason));
                await run.JudgeAsync(
                    "list_roles", "in their new order",
                    listed => listed.IndexOf($"(ID: {first})", StringComparison.Ordinal) is >= 0 and var above && listed.IndexOf($"(ID: {second})", StringComparison.Ordinal) > above
                        ? null : "The role that was placed higher is not listed first.",
                    tries: 1);
            }
        }

        // Placing roles numbers all of them anew, the bot's own included, so its place is read again.
        top = await TopRoleAsync(scene, await run.AskDiscordAsync("reorder_roles", "the roles in their new order", scene.Get($"/guilds/{scene.Guild}/roles"))) ?? top;
        highest = int.Parse(LiveJson.Text(top, "position")!, CultureInfo.InvariantCulture);
        await run.RefusalAsync(
            "reorder_roles", "above the bot's own role", "a bot can only place roles below its own highest one.", ["Discord error 50013"],
            ("moves", new[] { new { roleId = lower, position = highest + 1 } }));

        if (run.SkipsRoleEdit("save_role", "a role and a permission the bot may not edit"))
        {
            return;
        }

        // The value the role has already, so that nothing changes should Discord ever allow it.
        await run.RefusalAsync(
            "save_role", "the bot's own highest role", "a bot cannot edit its own highest role.", ["Discord error 50013"],
            ("roleId", LiveJson.Text(top, "id")), ("mentionable", LiveJson.Text(top, "mentionable") == "true"));

        if (NotHeld(roles, await MemberRolesAsync(scene)) is { } bit)
        {
            await run.RefusalAsync(
                "save_role", "a permission the bot does not have", "a bot can only give a role what it holds itself.", ["Discord error 50013"], ("roleId", lower), ("permissions", bit));
        }
        else
        {
            run.Fail("save_role", "a permission the bot does not have", "The test bot holds every permission, or its roles could not be read. It must not be an administrator.");
        }
    }

    /// <summary>What is refused about a role on a server with no boosts, and what Chordly never does.</summary>
    private static async Task RoleRefusalsAsync(ServerScene scene, string role)
    {
        var run = scene.Run;
        if (!run.SkipsRoleEdit("save_role", "what a server with no boosts cannot give a role"))
        {
            await RoleBoostsAsync(scene, role);
        }

        const string Never = "Chordly does not do this.";
        string[] administrator = ["Refusing to give a role the Administrator permission."];
        await run.RefusalAsync("save_role", "Administrator by name", Never, administrator, ("roleId", role), ("permissionNames", "ADMINISTRATOR"));
        await run.RefusalAsync("save_role", "Administrator by number", Never, administrator, ("roleId", role), ("permissions", "8"));
        await run.RefusalAsync("save_role", "@everyone", Never, ["Cannot edit the @everyone role"], ("roleId", scene.Server), ("mentionable", false));
        await run.RefusalAsync("delete_role", "@everyone", Never, ["Cannot delete the @everyone role"], ("roleId", scene.Server));
        await run.RefusalAsync("reorder_roles", "@everyone", Never, ["Cannot move the @everyone role"], ("moves", new[] { new { roleId = scene.Server, position = 1 } }));
    }

    /// <summary>The colours and pictures that Discord refuses a role on a server with no boosts. A refused edit counts as one.</summary>
    private static async Task RoleBoostsAsync(ServerScene scene, string role)
    {
        var run = scene.Run;
        const string NoColors = "gradient role colors need a perk that a server with no boosts lacks.";
        string[] colorsRefused = ["Discord error 670006", "gradient role colors need the enhanced role colors perk"];
        await run.RefusalAsync("save_role", "a gradient", NoColors, colorsRefused, ("roleId", role), ("color", 0x5865F2), ("secondaryColor", 0x57F287));

        // The only three colours Discord takes together, so that the missing perk is all there is to refuse.
        await run.RefusalAsync("save_role", "the holographic style", NoColors, colorsRefused, ("roleId", role), ("color", 11127295), ("secondaryColor", 16759788), ("tertiaryColor", 16761760));

        const string NoIcons = "role pictures and emoji need boost level 2.";
        string[] iconsRefused = ["Discord error 50101", "role pictures and emoji need level 2"];
        await run.RefusalAsync("save_role", "a picture", NoIcons, iconsRefused, ("roleId", role), ("icon", LiveFiles.Png(64)));
        if (scene.Download)
        {
            await run.RefusalAsync("save_role", "a picture from an address", NoIcons, iconsRefused, ("roleId", role), ("iconUrl", PictureUrl));
        }

        await run.RefusalAsync("save_role", "an emoji", NoIcons, iconsRefused, ("roleId", role), ("unicodeEmoji", "🦊"));
    }

    /// <summary>The line <c>list_roles</c> must have for a role with one colour.</summary>
    /// <param name="role">The role as Discord has it.</param>
    /// <returns>The line.</returns>
    private static string ListedRole(JsonNode? role)
    {
        var color = int.Parse(LiveJson.Text(role, "colors.primary_color") ?? "0", CultureInfo.InvariantCulture);
        return $"- {LiveJson.Text(role, "name")} (ID: {LiveJson.Text(role, "id")}) | Color: #{color:X6} | Position: {LiveJson.Text(role, "position")} | Permissions: {LiveJson.Text(role, "permissions")}";
    }

    /// <summary>The highest of the bot's own roles.</summary>
    private static async Task<JsonNode?> TopRoleAsync(ServerScene scene, JsonNode? roles)
    {
        var held = await MemberRolesAsync(scene);
        return (roles as JsonArray)?
            .Where(role => held.Contains(LiveJson.Text(role, "id")!))
            .MaxBy(role => int.Parse(LiveJson.Text(role, "position")!, CultureInfo.InvariantCulture));
    }

    private static async Task<HashSet<string>> MemberRolesAsync(ServerScene scene)
    {
        var member = await scene.Run.AskDiscordAsync("save_role", "the bot's own roles", scene.Get($"/guilds/{scene.Guild}/members/{scene.Bot}"));
        return [.. (LiveJson.At(member, "roles") as JsonArray ?? []).Select(id => id!.GetValue<string>()), scene.Server];
    }

    /// <summary>One permission that none of the bot's roles gives it.</summary>
    /// <param name="roles">The server's roles.</param>
    /// <param name="held">IDs of the bot's roles, with that of @everyone.</param>
    /// <returns>The permission as a number, or null when it has all of them.</returns>
    internal static string? NotHeld(JsonNode? roles, HashSet<string> held)
    {
        if (roles is not JsonArray list || held.Count < 2)
        {
            return null;
        }

        var bits = BigInteger.Zero;
        foreach (var role in list.Where(role => held.Contains(LiveJson.Text(role, "id")!)))
        {
            bits |= BigInteger.Parse(LiveJson.Text(role, "permissions")!, CultureInfo.InvariantCulture);
        }

        // Harmless ones, in case Discord does give one to the role, which nobody has.
        Permissions[] harmless = [Permissions.ViewGuildInsights, Permissions.PrioritySpeaker, Permissions.SendTtsMessages];
        return (bits & (ulong)Permissions.Administrator) != 0 ? null
            : harmless.Where(each => (bits & (ulong)each) == 0).Select(each => ((ulong)each).ToString(CultureInfo.InvariantCulture)).FirstOrDefault();
    }

    /// <summary>The bot as a member: its nickname and a role, read back. It keeps the role for the count at the end.</summary>
    private static async Task BotAsMemberAsync(ServerScene scene, string role)
    {
        var run = scene.Run;
        var before = await run.AskDiscordAsync("edit_member", "the bot's own nickname before", scene.Get($"/guilds/{scene.Guild}/members/{scene.Bot}"));
        if (before is null)
        {
            return;
        }

        var nickname = LiveJson.Text(before, "nick");
        try
        {
            await run.CallAsync("edit_member", "a nickname, with a reason", ("userId", scene.Bot), ("nickname", ServerPrefix + "-nick"), ("reason", LiveReason));
            await run.CallAsync("edit_member", "a role, with a reason", ("userId", scene.Bot), ("addRoleIds", role), ("reason", LiveReason));
            await run.ShowsAsync("get_members", "the new nickname and role", [$"Nickname: {ServerPrefix}-nick\n", $"Effective name: {ServerPrefix}-nick\n", role], ("userId", scene.Bot));
        }
        finally
        {
            await LiveStop.PutBackAsync(async () =>
            {
                await run.CallAsync("edit_member", "the nickname as it was", ("userId", scene.Bot), ("nickname", nickname ?? string.Empty));
                await run.LeftBehindAsync("edit_member", "the nickname as it was, read back", scene.Get($"/guilds/{scene.Guild}/members/{scene.Bot}"), ("nick", nickname));
            });
        }
    }

    /// <summary>
    /// The total of a role, and that a lookup goes on without it when Discord allows no more reads of the counts: it allows three in
    /// about two minutes.
    /// </summary>
    private static async Task RoleTotalsAsync(ServerScene scene, string role)
    {
        var run = scene.Run;
        var holder = $"(ID: {scene.Bot})";
        await run.ShowsSoonAsync("get_members", "of a role, with its total", ["members with the role", holder, "\n1 members have this role in total."], ("roleId", role));

        var last = string.Empty;
        for (var tries = 0; tries < 4 && !last.Contains(NoTotal, StringComparison.Ordinal); tries++)
        {
            last = await run.QuietAsync("get_members", ("roleId", role));
        }

        run.Check(
            "get_members", "of a role, when its total may not be read again", last.Contains(NoTotal, StringComparison.Ordinal) && last.Contains(holder, StringComparison.Ordinal),
            "Five lookups in a row did not end in one that lists the member and says that the total is not shown.");
    }

    /// <summary>What a role lookup says when it did not get the role's total.</summary>
    private const string NoTotal = "The role's total is not shown: Discord limits how often it can be read.";

    /// <summary>What the parts of <c>get_server</c> say, against what Discord says when asked for the same.</summary>
    private static async Task SectionsAsync(ServerScene scene, string role)
    {
        var run = scene.Run;
        var guild = scene.Guild;
        const string Step = "what the parts are checked against";
        var server = await run.AskDiscordAsync("get_server", Step, scene.Get($"/guilds/{guild}"));
        var channels = await run.AskDiscordAsync("get_server", Step, scene.Get($"/guilds/{guild}/channels"));
        var widget = await run.AskDiscordAsync("get_server", Step, scene.Get($"/guilds/{guild}/widget"));
        var welcome = await run.AskDiscordAsync("get_server", Step, scene.Get($"/guilds/{guild}/welcome-screen"));
        var onboarding = await run.AskDiscordAsync("get_server", Step, scene.Get($"/guilds/{guild}/onboarding"));
        var integrations = await run.AskDiscordAsync("get_server", Step, scene.Get($"/guilds/{guild}/integrations"));
        var regions = await run.AskDiscordAsync("get_server", Step, scene.Get($"/guilds/{guild}/regions"));
        if (server is null || channels is null || widget is null || welcome is null || onboarding is null || integrations is null || regions is null)
        {
            return; // each has its failed line
        }

        (string, string)[] expected =
        [
            ("the server's name", "Server Name: " + LiveJson.Text(server, "name")),
            ("the server's ID", "Server ID: " + scene.Server),
            ("the number of voice channels", " - Voice: " + Count(ChannelType.VoiceGuildChannel)),
            ("the number of categories", " - Categories: " + Count(ChannelType.CategoryChannel)),
            ("the number of forums", " - Forum: " + Count(ChannelType.ForumGuildChannel)),
            ("the boost tier", " - Tier: " + LiveJson.Text(server, "premium_tier")),
            .. ServerSettingsShown(server),
            ("the Community feature in the preview", "COMMUNITY"),
            ("the widget's settings", $"Widget:\n - Enabled: {(LiveJson.Text(widget, "enabled") == "true" ? "True" : "False")}, invite channel: {LiveJson.Text(widget, "channel_id") ?? "none"}"),
            ("the welcome screen's text", "Welcome screen:\n - Description: " + (LiveJson.Text(welcome, "description") ?? "none")),
            .. (LiveJson.At(welcome, "welcome_channels") as JsonArray ?? []).Select(channel => ("a welcome screen channel", $" - Channel {LiveJson.Text(channel, "channel_id")}: {LiveJson.Text(channel, "description")}")),
            ("whether onboarding is on", $"Onboarding:\n - Enabled: {(LiveJson.Text(onboarding, "enabled") == "true" ? "True" : "False")}, mode: {(LiveJson.Text(onboarding, "mode") == "1" ? "Advanced" : "Default")}, default channels: "),
            .. (integrations as JsonArray ?? []).Select(each => ("an integration", $" - {LiveJson.Text(each, "name")} (ID: {LiveJson.Text(each, "id")}) | ")),
            .. (regions as JsonArray ?? []).Select(each => ("a voice region", $" - {LiveJson.Text(each, "name")} ({LiveJson.Text(each, "id")})")),
            ("the prune estimate", $" members inactive for 30 days or more and without roles or with only the roles {role} would be removed by prune_members"),
        ];
        await run.ShowsAsync(
            "get_server", "what the parts say", expected, tries: 1,
            ("include", "preview,widget,welcome_screen,onboarding,integrations,voice_regions,prune_estimate"), ("pruneDays", 30), ("pruneRoleIds", role));

        var welcomeMessage = await run.AskDiscordAsync("get_server", Step, async () => await scene.Get($"/guilds/{guild}/new-member-welcome")() ?? new JsonObject());
        if (welcomeMessage is not null)
        {
            var enabled = LiveJson.Text(welcomeMessage, "enabled");
            await run.ShowsAsync("get_server", "what the new member welcome says", ["New member welcome:\n - " + (enabled is null ? "not set up" : "Enabled: " + enabled)], ("include", "new_member_welcome"));
        }

        // Nobody has asked to join the test server, but Discord has to take each status. A refused list is a failed line.
        foreach (var status in (string[])["SUBMITTED", "APPROVED", "REJECTED"])
        {
            await run.ShowsAsync("get_server", $"join requests, {status}", ["Join requests:\n - ", $" with status {status}"], ("include", "join_requests"), ("joinRequestStatus", status));
        }

        string Count(ChannelType type)
            => (channels as JsonArray ?? []).Count(channel => LiveJson.Text(channel, "type") == ((int)type).ToString(CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture) + "\n";
    }

    /// <summary>What the first part of <c>get_server</c> must say of the server's settings.</summary>
    /// <param name="server">The server as Discord has it.</param>
    /// <returns>What each text is, and the text.</returns>
    private static (string What, string Text)[] ServerSettingsShown(JsonNode server)
    {
        return
        [
            ("the verification level", $" - Verification level: {(VerificationLevel)Number("verification_level")}\n"),
            ("the default notifications", $" - Default notifications: {(DefaultMessageNotificationLevel)Number("default_message_notifications")}\n"),
            ("the content filter", $" - Content filter: {(ContentFilter)Number("explicit_content_filter")}\n"),
            ("the locale", " - Locale: " + LiveJson.Text(server, "preferred_locale")),
            ("the description", LiveJson.Text(server, "description") is { Length: > 0 } description ? "\nDescription: " + description : string.Empty),
        ];

        int Number(string field) => int.Parse(LiveJson.Text(server, field)!, CultureInfo.InvariantCulture);
    }

    /// <summary>A rule of each kind with every setting it takes, read back from the tool and, for what that leaves out, from Discord.</summary>
    /// <returns>ID of the keyword rule, for the audit log, or null.</returns>
    private static async Task<string?> AutoModerationAsync(ServerScene scene, string role, string alerts, string exempt)
    {
        var run = scene.Run;
        List<string> made = [];
        var keyword = await RuleAsync(
            "keyword", ["| Keyword on MessageSend | disabled | actions: ", "BlockMessage", $"SendAlertMessage to {alerts}", "Timeout for 60s", $"| keywords: {Nonsense}*", "| regex: 1 patterns", "| allowed: 1", "| exempt roles: 1, channels: 1"],
            ("eventType", "message_send"), ("keywords", new[] { Nonsense + "*" }), ("regexPatterns", new[] { Nonsense + "[0-9]{9}" }), ("allowList", new[] { Nonsense + "ok" }),
            ("blockMessage", true), ("blockMessageText", "Not here"), ("alertChannelId", alerts), ("timeoutSeconds", 60), ("exemptRoleIds", role), ("exemptChannelIds", exempt), ("reason", LiveReason));
        if (keyword is not null)
        {
            var kept = scene.Get($"/guilds/{scene.Guild}/auto-moderation/rules/{keyword}");
            await run.LeftBehindAsync(
                "save_automod_rule", "what the keyword rule holds", kept,
                ("trigger_metadata.regex_patterns.0", Nonsense + "[0-9]{9}"), ("trigger_metadata.allow_list.0", Nonsense + "ok"), ("actions.0.metadata.custom_message", "Not here"),
                ("exempt_roles.0", role), ("exempt_channels.0", exempt), ("enabled", "false"));

            // Trigger fields replace the whole trigger setting, and action fields all of the actions.
            await run.CallAsync("save_automod_rule", "replace the words and the actions", ("ruleId", keyword), ("keywords", new[] { Nonsense }), ("blockMessageText", "Still not here"));
            await run.LeftBehindAsync(
                "save_automod_rule", "that the words and the actions were replaced", kept,
                ("trigger_metadata.keyword_filter.0", Nonsense), ("trigger_metadata.keyword_filter.1", null), ("trigger_metadata.regex_patterns.0", null), ("trigger_metadata.allow_list.0", null),
                ("actions.0.type", "1"), ("actions.0.metadata.custom_message", "Still not here"), ("actions.1", null), ("exempt_roles.0", role));
            await run.CallAsync("save_automod_rule", "switch on and clear the exemptions", ("ruleId", keyword), ("enabled", true), ("exemptRoleIds", ""), ("exemptChannelIds", ""));
            await run.ShowsAsync("get_automod_rules", "the edited keyword rule", [$"{ServerPrefix}-keyword (ID: {keyword}) | Keyword on MessageSend | enabled | actions: BlockMessage | keywords: {Nonsense}"], ("ruleId", keyword));
            await run.LeftBehindAsync("save_automod_rule", "that the exemptions were cleared", kept, ("enabled", "true"), ("exempt_roles.0", null), ("exempt_channels.0", null));
        }

        // A server can have one rule of each of these kinds, so one that is already there is in the way.
        var rules = await run.AskDiscordAsync("save_automod_rule", "the rules that are there", scene.Get($"/guilds/{scene.Guild}/auto-moderation/rules"));
        if (rules is not null)
        {
            if (Free("spam", 3))
            {
                await RuleAsync("spam", ["| Spam on MessageSend | disabled | actions: BlockMessage"], ("blockMessage", true));
            }

            if (Free("keyword_preset", 4))
            {
                var preset = await RuleAsync(
                    "keyword_preset", ["| KeywordPreset on MessageSend | disabled | actions: BlockMessage", "| presets: Profanity, SexualContent, Slurs", "| allowed: 1"],
                    ("presets", new[] { "profanity", "sexual_content", "slurs" }), ("allowList", new[] { Nonsense }), ("blockMessage", true));
                if (preset is not null)
                {
                    await run.CallAsync("save_automod_rule", "other presets", ("ruleId", preset), ("presets", new[] { "slurs" }));
                    await run.ShowsAsync("get_automod_rules", "the edited preset rule", ["| presets: Slurs"], ("ruleId", preset));
                }
            }

            if (OfType(5) is { } theirs)
            {
                // The server can have one rule of this kind. The one Discord makes for a Community server is not a bot's to change; it
                // is sent the state it has, so that nothing changes if Discord ever takes it.
                await run.RefusalAsync(
                    "save_automod_rule", "the mention rule Discord made", "Discord lets no bot change that rule.", ["Discord API error 404"],
                    ("ruleId", LiveJson.Text(theirs, "id")), ("enabled", LiveJson.Text(theirs, "enabled") == "true"));
                var now = await run.AskDiscordAsync("save_automod_rule", "the mention rule Discord made, read back", scene.Get($"/guilds/{scene.Guild}/auto-moderation/rules/{ulong.Parse(LiveJson.Text(theirs, "id")!, CultureInfo.InvariantCulture)}"));
                run.Check("save_automod_rule", "the mention rule is as it was", JsonNode.DeepEquals(now, theirs), "It is not the same as before.");
            }
            else if (Free("mention_spam", 5))
            {
                var mentions = await RuleAsync(
                    "mention_spam", ["| MentionSpam on MessageSend | disabled | actions: ", "BlockMessage", $"SendAlertMessage to {alerts}", "Timeout for 120s", "| mention limit: 7"],
                    ("mentionLimit", 7), ("mentionRaidProtection", true), ("blockMessage", true), ("alertChannelId", alerts), ("timeoutSeconds", 120));
                if (mentions is not null)
                {
                    var kept = scene.Get($"/guilds/{scene.Guild}/auto-moderation/rules/{mentions}");
                    await run.LeftBehindAsync("save_automod_rule", "the protection from mention raids", kept, ("trigger_metadata.mention_raid_protection_enabled", "true"));
                    await run.CallAsync("save_automod_rule", "another mention limit", ("ruleId", mentions), ("mentionLimit", 8), ("mentionRaidProtection", false));
                    await run.LeftBehindAsync("save_automod_rule", "the edited mention rule", kept, ("trigger_metadata.mention_total_limit", "8"), ("trigger_metadata.mention_raid_protection_enabled", "false"));
                }
            }

            if (Free("member_profile", 6))
            {
                await RuleAsync(
                    "member_profile", ["| UserProfile on UserUpdate | disabled | actions: ", "BlockUserInteraction", $"SendAlertMessage to {alerts}", $"| keywords: {Nonsense}", "| regex: 1 patterns", "| allowed: 1"],
                    ("eventType", "member_update"), ("keywords", new[] { Nonsense }), ("regexPatterns", new[] { Nonsense + "[0-9]{9}" }), ("allowList", new[] { Nonsense + "ok" }),
                    ("blockUserInteraction", true), ("alertChannelId", alerts));
            }
        }

        foreach (var rule in made)
        {
            await run.RemoveAsync("delete_automod_rule", "a rule of the server steps", ("ruleId", rule), ("reason", LiveReason));
        }

        await run.LacksAsync("get_automod_rules", "without the deleted rules", [.. made]);
        return keyword;

        // Makes a rule that is off unless said otherwise, and reads it with the tool.
        async Task<string?> RuleAsync(string kind, string[] shown, params (string Name, object? Value)[] settings)
        {
            var id = IdIn(await run.ShowsAsync("save_automod_rule", $"new {kind} rule", shown, [("name", $"{ServerPrefix}-{kind}"), ("triggerType", kind), ("enabled", false), .. settings]));
            if (id is not null)
            {
                made.Add(id);
                await run.ShowsAsync("get_automod_rules", $"the {kind} rule", [$"{ServerPrefix}-{kind} (ID: {id}) ", .. shown], ("ruleId", id));
            }

            return id;
        }

        JsonNode? OfType(int type)
            => (rules as JsonArray)?.FirstOrDefault(rule => LiveJson.Text(rule, "trigger_type") == type.ToString(CultureInfo.InvariantCulture));

        bool Free(string kind, int type)
        {
            if (OfType(type) is null)
            {
                return true;
            }

            run.Skip("save_automod_rule", $"the server already has its one {kind} rule; delete it to have this checked");
            return false;
        }
    }

    /// <summary>Webhooks: the picture, the channel, the hidden token, and every way to post through one.</summary>
    /// <returns>ID of the webhook that was made in the text channel, for the audit log, or null.</returns>
    private static async Task<string?> WebhooksAsync(ServerScene scene, string channel, string other, string? forum)
    {
        var run = scene.Run;
        var created = await run.CallAsync("save_webhook", "new, with a picture and a reason", ("channelId", channel), ("name", ServerPrefix + "-hook"), ("avatar", LiveFiles.Png(64)), ("reason", LiveReason));
        if (IdIn(created) is not { } hook || IdIn(created, HookUrl()) is not { } url)
        {
            return null;
        }

        await PostsAsync(scene, channel, url);
        if (forum is not null)
        {
            await ForumPostsAsync(scene, forum);
        }

        var kept = scene.Get($"/webhooks/{hook}");
        var first = LiveJson.Text(await run.AskDiscordAsync("save_webhook", "the new webhook", kept), "avatar");
        await run.CallAsync("save_webhook", "another picture", ("webhookId", hook), ("avatar", LiveFiles.Png(96)));
        var second = LiveJson.Text(await run.AskDiscordAsync("save_webhook", "the webhook's other picture", kept), "avatar");
        run.Check("save_webhook", "both pictures", first is not null && second is not null && first != second, "The webhook did not get one picture and then another.");
        await run.CallAsync("save_webhook", "no picture, another name and channel", ("webhookId", hook), ("avatar", ""), ("name", ServerPrefix + "-moved"), ("channelId", other));
        await run.LeftBehindAsync("save_webhook", "the moved webhook", kept, ("avatar", null), ("name", ServerPrefix + "-moved"), ("channel_id", other));

        var token = url[(url.LastIndexOf('/') + 1)..];
        foreach (var (step, argument) in new[] { ("one, by its ID", ("webhookId", (object?)hook)), ("those of a channel", ("channelId", other)), ("those of the server", ("guildId", scene.Server)) })
        {
            var listed = await run.ShowsAsync("get_webhooks", step, [$"- (ID: {hook}) **[{ServerPrefix}-moved]** https://discord.com/api/webhooks/{hook}/<token hidden> | Channel: {other}"], argument);
            run.Check("get_webhooks", step + ", without its token", listed?.Contains(token, StringComparison.Ordinal) == false, "The token is shown, or there was no answer.");
        }

        await run.RemoveAsync("delete_webhook", "the webhook of the server steps", ("webhookId", hook), ("reason", LiveReason));
        await run.LacksAsync("get_webhooks", "without the deleted one", [hook]);
        return hook;
    }

    /// <summary>Messages through a webhook in a text channel, as Discord keeps them.</summary>
    private static async Task PostsAsync(ServerScene scene, string channel, string url)
    {
        var run = scene.Run;
        const string Tool = "send_webhook_message";
        const string Courier = "Chordly live courier";
        await PostedAsync(
            "with an embed, a name and a picture", [("author.username", Courier), ("content", "from a courier"), ("embeds.0.title", SentTitle), ("embeds.0.description", SentDescription), ("embeds.0.color", "5793266")],
            ("message", "from a courier"), ("username", Courier), ("avatarUrl", PictureUrl), ("embed", new { title = SentTitle, description = SentDescription, color = 0x5865F2 }));

        await PostedAsync(
            "with every part of an embed",
            [("embeds.0.url", "https://example.com/chordly"), ("embeds.0.footer.text", "The footer"), ("embeds.0.image.url", LiveMessages.PictureUrl), ("embeds.0.fields.0.name", "First"), ("embeds.0.fields.0.inline", "true"), ("embeds.0.fields.1.value", "two")],
            ("embed", LiveMessages.FullEmbed));

        // 4 hides link previews and 4096 is a silent message.
        await PostedAsync("without previews and silent", [("flags", "4100")], ("message", "https://example.com"), ("suppressEmbeds", true), ("silent", true));
        await PostedAsync(
            "with a poll", [("poll.question.text", "Does the webhook work?"), ("poll.answers.0.poll_media.text", "Yes"), ("poll.answers.1.poll_media.text", "No"), ("poll.allow_multiselect", "true")],
            ("poll", new { question = "Does the webhook work?", answers = new[] { "Yes", "No" }, durationHours = 2, allowMultiselect = true }));

        async Task PostedAsync(string step, (string, string?)[] fields, params (string Name, object? Value)[] arguments)
        {
            if (IdIn(await run.CallAsync(Tool, step, [("webhookUrl", url), .. arguments]), MessageId()) is { } message)
            {
                var kept = await run.LeftBehindAsync(Tool, step + ", as Discord has it", scene.Get($"/channels/{channel}/messages/{message}"), fields);
                if (arguments.Any(argument => argument.Name == "avatarUrl"))
                {
                    // Discord fetches the picture after it has answered.
                    var again = scene.Get($"/channels/{channel}/messages/{message}");
                    var shown = LiveJson.Text(kept, "author.avatar") is not null || await UntilAsync(async () => LiveJson.Text(await again(), "author.avatar") is not null);
                    run.Check(Tool, "the picture for one message", shown, "The message has no picture.");
                }
            }
        }
    }

    /// <summary>A webhook of a forum: a new post with a tag, and a message into that post.</summary>
    private static async Task ForumPostsAsync(ServerScene scene, string forum)
    {
        var run = scene.Run;
        const string Tool = "send_webhook_message";
        var tag = LiveJson.Text(await run.AskDiscordAsync(Tool, "the forum's tag", scene.Get($"/channels/{forum}")), "available_tags.0.id");
        var url = IdIn(await run.CallAsync("save_webhook", "new, in a forum", ("channelId", forum), ("name", ServerPrefix + "-forum-hook")), HookUrl());
        if (tag is null || url is null)
        {
            run.Fail(Tool, "a forum post", "The forum has no tag or no webhook.");
            return;
        }

        var post = IdIn(
            await run.CallAsync(Tool, "a new forum post with a tag", ("webhookUrl", url), ("message", "a post"), ("threadName", ServerPrefix + "-post"), ("appliedTagIds", tag)), PostedIn());
        if (post is null)
        {
            return;
        }

        await run.LeftBehindAsync(Tool, "the forum post, as Discord has it", scene.Get($"/channels/{post}"), ("name", ServerPrefix + "-post"), ("parent_id", forum), ("applied_tags.0", tag));
        await run.ShowsAsync(Tool, "into the forum post", [$" in channel {post}"], ("webhookUrl", url), ("message", "a second message"), ("threadId", post));
        await run.ShowsSoonAsync("read_messages", "what the webhook posted into the forum post", ["a second message"], ("channelId", post), ("count", 5));
    }

    /// <summary>
    /// Templates. A server has one at most, so this one is deleted again before the older template steps make theirs, and one that
    /// is not the run's own is left alone.
    /// </summary>
    private static async Task TemplatesAsync(ServerScene scene, string role)
    {
        var run = scene.Run;
        var templates = scene.Get($"/guilds/{scene.Guild}/templates");
        if (await run.AskDiscordAsync("save_template", "the templates that are there", templates) is not JsonArray there)
        {
            return;
        }

        if (there.Count > 0)
        {
            await SecondAsync();
            run.Skip("save_template", "the server has a template that is not the run's, so none was made or changed; delete it to have this checked");
            return;
        }

        var created = await run.CallAsync("save_template", "new, for the server steps", ("name", ServerPrefix + "-template"), ("description", "Made by the live test"));
        if (IdIn(created, TemplateCode()) is not { } code)
        {
            return;
        }

        try
        {
            run.Check("save_template", "the link to the new template", created!.Contains("Link: https://discord.new/" + code, StringComparison.Ordinal), "The answer has no link.");
            await run.LeftBehindAsync("save_template", "the new template", templates, ("0.code", code), ("0.name", ServerPrefix + "-template"), ("0.description", "Made by the live test"));
            await SecondAsync();
            await run.CallAsync("save_template", "another description only", ("code", code), ("description", "Changed by the live test"));
            await run.LeftBehindAsync("save_template", "the edited template", templates, ("0.name", ServerPrefix + "-template"), ("0.description", "Changed by the live test"));
            await run.RefusalAsync(
                "save_template", "a link instead of a code", "the tool takes the code alone, because it becomes part of an address.", ["is not a template code"],
                ("code", "https://discord.new/" + code), ("description", "not saved"));

            if (!run.SkipsRoleEdit("save_template", "a template that is behind the server"))
            {
                await run.CallAsync("save_role", "a change the template does not have", ("roleId", role), ("hoist", true));
                await run.ShowsSoonAsync("get_server", "a template that is behind", [$" - {ServerPrefix}-template | code {code} | used 0 times | has unsynced changes"], ("include", "templates"));
            }

            await run.ShowsAsync("save_template", "sync only", [", synced with the server."], ("code", code), ("sync", true));
            await run.LacksAsync("get_server", "a template that is up to date", ["has unsynced changes"], ("include", "templates"));
        }
        finally
        {
            await LiveStop.PutBackAsync(() => run.RemoveAsync("delete_template", "the template of the server steps", ("code", code)));
        }

        await run.LacksAsync("get_server", "without the deleted template", [code], ("include", "templates"));

        Task SecondAsync() => run.RefusalAsync(
            "save_template", "a second one", "a server has at most one template.", ["Discord error 30031"], ("name", ServerPrefix + "-second"));
    }

    /// <summary>Reads the server's own settings, once, so that what they are put back to is never what a step left.</summary>
    /// <returns>The settings, or null when they cannot be read or the server is not fit for the steps on them.</returns>
    private static async Task<LiveServerSettings?> ReadSettingsAsync(ServerScene scene)
    {
        try
        {
            var settings = await LiveServerSettings.ReadAsync(scene.Rest, scene.Guild);
            if (settings.Has("COMMUNITY"))
            {
                return settings;
            }

            scene.Run.Fail("edit_server", "read the settings", "Nothing was changed: the test server has to be a Community server.");
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            scene.Run.Fail("edit_server", "read the settings", "Nothing was changed, because the settings could not be read first: " + e.Message);
        }

        return null;
    }

    /// <summary>Does steps that change the server's own settings, and puts all of them back as they were.</summary>
    /// <param name="scene">What the steps share.</param>
    /// <param name="things">What holds the settings as they were. Without them no step is done, and the report says so already.</param>
    /// <param name="steps">The steps. They are given the settings as they were.</param>
    private static async Task WithSettingsAsync(ServerScene scene, ServerThings things, Func<LiveServerSettings, Task> steps)
    {
        if (things.Settings is not { } settings)
        {
            return;
        }

        var run = scene.Run;
        try
        {
            await steps(settings);
        }
        finally
        {
            var left = await settings.RestoreAsync(TimeSpan.FromSeconds(10));
            run.Check("edit_server", "every setting as it was before", left.Count == 0, "Not as before: " + string.Join("; ", left));
        }
    }

    /// <summary>The settings that are one value each. A Community server has to scan everyone's files, so that filter is sent as it is.</summary>
    private static async Task PlainSettingsAsync(ServerScene scene, LiveServerSettings settings)
    {
        var run = scene.Run;
        var before = settings.Before.Guild;
        var name = LiveServerSettings.Marked(LiveJson.Text(before, "name"), 100);
        var description = LiveServerSettings.Marked(LiveJson.Text(before, "description"), 120).TrimStart();
        var verification = Other("verification_level", 3, 2);
        var notifications = Other("default_message_notifications", 1, 0);
        await run.ShowsAsync(
            "edit_server", "name, description and moderation", [": name, description, verification level, default notifications, content filter."],
            ("name", name), ("description", description), ("verificationLevel", verification == 3 ? "high" : "medium"), ("defaultNotifications", notifications == 1 ? "only_mentions" : "all_messages"),
            ("contentFilter", "all_members"), ("reason", LiveReason));
        await run.ShowsAsync(
            "get_server", "the edited name, description and moderation",
            [
                ("the new name", "Server Name: " + name), ("the new description", "\nDescription: " + description),
                ("the new verification level", $" - Verification level: {(VerificationLevel)verification}\n"),
                ("the new default notifications", $" - Default notifications: {(DefaultMessageNotificationLevel)notifications}\n"),
                ("the content filter", $" - Content filter: {(ContentFilter)2}\n"),
            ],
            tries: 1);

        var locale = LiveJson.Text(before, "preferred_locale") == "de" ? "fr" : "de";
        var timeout = Other("afk_timeout", 900, 1800);
        var bar = LiveJson.Text(before, "premium_progress_bar_enabled") != "true";
        await run.ShowsAsync(
            "edit_server", "locale, boost bar, idle time and hidden messages", [": AFK timeout, locale, boost progress bar, system channel messages."],
            ("preferredLocale", locale), ("premiumProgressBar", bar), ("afkTimeoutSeconds", timeout),
            ("systemChannelFlags", "join_messages, boost_messages, setup_tips, join_sticker_buttons, role_subscription_messages, role_subscription_sticker_buttons"));
        await run.ShowsAsync("get_server", "the edited locale", [" - Locale: " + locale]);
        await run.LeftBehindAsync(
            "edit_server", "the edited boost bar, idle time and hidden messages", scene.Get($"/guilds/{scene.Guild}"),
            ("premium_progress_bar_enabled", bar ? "true" : "false"), ("afk_timeout", timeout.ToString(CultureInfo.InvariantCulture)), ("system_channel_flags", "63"));
        await run.CallAsync("edit_server", "hide no messages", ("systemChannelFlags", ""));
        await run.LeftBehindAsync("edit_server", "that no messages are hidden", scene.Get($"/guilds/{scene.Guild}"), ("system_channel_flags", "0"));

        int Other(string field, int one, int another) => LiveJson.Text(before, field) == one.ToString(CultureInfo.InvariantCulture) ? another : one;
    }

    /// <summary>
    /// The idle, system and safety channels, which are set and then cleared.
    /// </summary>
    private static async Task ChannelSettingsAsync(ServerScene scene, string text, string other, string voice)
    {
        var run = scene.Run;
        var kept = scene.Get($"/guilds/{scene.Guild}");
        await run.ShowsAsync(
            "edit_server", "idle, system and safety channels", [": AFK channel, system channel, safety alerts channel."],
            ("afkChannelId", voice), ("systemChannelId", text), ("safetyAlertsChannelId", other));
        await run.LeftBehindAsync("edit_server", "the idle, system and safety channels", kept, ("afk_channel_id", voice), ("system_channel_id", text), ("safety_alerts_channel_id", other));
        await run.CallAsync("edit_server", "clear three channels", ("afkChannelId", ""), ("systemChannelId", ""), ("safetyAlertsChannelId", ""));
        await run.LeftBehindAsync("edit_server", "that three channels are cleared", kept, ("afk_channel_id", null), ("system_channel_id", null), ("safety_alerts_channel_id", null));
    }

    /// <summary>
    /// The rules and updates channels, which a Community server has to have. Discord takes only a rules channel the bot can write in,
    /// so the bot is given that in the one there is, to be able to go back to it.
    /// </summary>
    private static async Task RulesChannelAsync(ServerScene scene, LiveServerSettings settings, string text, string other)
    {
        var run = scene.Run;
        await run.RefusalAsync(
            "edit_server", "updates channel", "Discord refuses it to a bot that has Manage Server but not Administrator.", ["Discord error 50013"], ("publicUpdatesChannelId", other));
        if (LiveJson.Text(settings.Before.Guild, "public_updates_channel_id") is { } updates)
        {
            await run.CallAsync("edit_server", "the updates channel it has", ("publicUpdatesChannelId", updates));
        }

        if (LiveJson.Text(settings.Before.Guild, "rules_channel_id") is not { } rules)
        {
            run.Skip("edit_server", "the server has no rules channel to go back to; choose one to have it checked");
            return;
        }

        var bot = ulong.Parse(scene.Bot, CultureInfo.InvariantCulture);
        var place = ulong.Parse(rules, CultureInfo.InvariantCulture);
        var overwrites = LiveJson.At(await run.AskDiscordAsync("edit_server", "the rules channel", scene.Get($"/channels/{place}")), "permission_overwrites") as JsonArray;
        var own = overwrites?.FirstOrDefault(each => LiveJson.Text(each, "id") == scene.Bot);
        var isLeft = LiveJson.Text(own, "allow") == ((ulong)Permissions.SendMessages).ToString(CultureInfo.InvariantCulture) && LiveJson.Text(own, "deny") == "0"; // by a run that was killed
        if (overwrites is null || (own is not null && !isLeft))
        {
            run.Skip("edit_server", "the rules channel could not be read, or has a permission overwrite for the bot already; take that away to have it checked");
            return;
        }

        try
        {
            await scene.Rest.ModifyGuildChannelPermissionsAsync(place, new PermissionOverwriteProperties(bot, PermissionOverwriteType.User) { Allowed = Permissions.SendMessages }, cancellationToken: LiveStop.Token);
            await run.ShowsAsync("edit_server", "rules channel", [": rules channel."], ("rulesChannelId", text));
            await run.LeftBehindAsync("edit_server", "the other rules channel", scene.Get($"/guilds/{scene.Guild}"), ("rules_channel_id", text));
            await run.CallAsync("edit_server", "the rules channel there was", ("rulesChannelId", rules));
            await run.LeftBehindAsync("edit_server", "the rules channel there was, as Discord has it", scene.Get($"/guilds/{scene.Guild}"), ("rules_channel_id", rules));
        }
        catch (Exception e) when (e is RestException or RestRateLimitedException)
        {
            run.Fail("edit_server", "rules channel", "The bot could not be allowed to write in the rules channel: " + e.Message);
        }
        finally
        {
            // Back first, whatever happened: without the permission the bot can no longer do it.
            await TryAsync("The rules channel could not be put back", token => RawRest.SendAsync(scene.Rest, HttpMethod.Patch, $"/guilds/{scene.Guild}", new JsonObject { ["rules_channel_id"] = rules }, properties: null, token));
            await TryAsync("What the bot was allowed in the rules channel could not be taken away", token => scene.Rest.DeleteGuildChannelPermissionAsync(place, bot, cancellationToken: token));
        }

        async Task TryAsync(string failure, Func<CancellationToken, Task> request)
        {
            using CancellationTokenSource limit = new(scene.Patience); // and not the test's own: this is done even when it is cancelled
            try
            {
                await request(limit.Token);
            }
            catch (Exception e) when (e is RestException or RestRateLimitedException or HttpRequestException or OperationCanceledException)
            {
                run.Fail("edit_server", "rules channel", failure + ": " + e.Message);
            }
        }
    }

    /// <summary>Gives the server another icon and then the one it had, which has the same hash as before.</summary>
    private static async Task OtherIconAsync(ServerScene scene, LiveServerSettings settings, string hash)
    {
        const string Tool = "edit_server";
        var run = scene.Run;
        var kept = scene.Get($"/guilds/{scene.Guild}");
        string original;
        try
        {
            using var http = new HttpClient();
            original = "data:image/png;base64," + Convert.ToBase64String(await http.GetByteArrayAsync($"https://cdn.discordapp.com/icons/{scene.Server}/{hash}.png?size=4096", LiveStop.Token));
        }
        catch (HttpRequestException e)
        {
            run.Fail(Tool, "the server's own icon", "The icon was not changed, because it could not be downloaded first: " + e.Message);
            return;
        }

        settings.Icon = original;

        // The same picture first: when Discord would not keep it as it was, nothing else is tried.
        await run.CallAsync(Tool, "the icon it has", ("icon", original));
        if (!await IsAsync("the icon it has is still the same", now => now == hash))
        {
            return;
        }

        try
        {
            await run.CallAsync(Tool, "another icon", ("icon", LiveFiles.Png(128)));
            await IsAsync("the other icon", now => now is not null && now != hash);
        }
        finally
        {
            await LiveStop.PutBackAsync(async () =>
            {
                await run.CallAsync(Tool, "the icon it had", ("icon", original));
                await IsAsync("the icon it had is back", now => now == hash);
            });
        }

        async Task<bool> IsAsync(string step, Func<string?, bool> right)
        {
            var holds = right(LiveJson.Text(await run.AskDiscordAsync(Tool, step, kept), "icon"));
            run.Check(Tool, step, holds, "The server has another icon than it should.");
            return holds;
        }
    }

    /// <summary>
    /// The server's pictures. An icon the server has is put back from Discord's own copy, which it takes as the same picture. The others need what the test server lacks, which Discord leaves out without an error.
    /// </summary>
    private static async Task PictureSettingsAsync(ServerScene scene, LiveServerSettings settings)
    {
        var run = scene.Run;
        var kept = scene.Get($"/guilds/{scene.Guild}");
        if (settings.Before.Guild["icon"] is null)
        {
            await run.CallAsync("edit_server", "an icon", ("icon", LiveFiles.Png(128)));
            run.Check("edit_server", "the icon", LiveJson.Text(await run.AskDiscordAsync("edit_server", "the server with an icon", kept), "icon") is not null, "The server has no icon.");
            await run.CallAsync("edit_server", "no icon", ("icon", ""));
            await run.LeftBehindAsync("edit_server", "that the icon is gone", kept, ("icon", null));
        }
        else
        {
            await OtherIconAsync(scene, settings, LiveJson.Text(settings.Before.Guild, "icon")!);
        }

        if (settings.Has("INVITE_SPLASH") || settings.Has("BANNER") || settings.Has("DISCOVERABLE"))
        {
            run.Skip("edit_server", "the server has a perk for its pictures, so there is nothing for Discord to leave out");
            return;
        }

        var picture = LiveFiles.Png(512);
        await run.ShowsAsync(
            "edit_server", "a splash and a banner without the perks",
            ["Discord did not apply the invite splash (needs the invite splash perk, boost level 1) or the server banner (needs the banner perk, boost level 2); the server probably lacks what it needs."],
            ("splash", picture), ("banner", picture));

        // Discord documents this one for servers with the DISCOVERABLE feature, but a Community server can have it too.
        if (settings.Before.Guild["discovery_splash"] is null)
        {
            await run.ShowsAsync("edit_server", "a discovery splash", [": discovery splash."], ("discoverySplash", picture));
            var splash = await run.AskDiscordAsync("edit_server", "the discovery splash", kept);
            run.Check("edit_server", "the discovery splash, as Discord has it", LiveJson.Text(splash, "discovery_splash") is not null, "Discord did not keep it.");
            await run.CallAsync("edit_server", "no discovery splash", ("discoverySplash", ""));
        }
        else
        {
            run.Skip("edit_server", "the server has a discovery splash, which could not be put back exactly; remove it to have it checked");
        }

        await run.ShowsAsync("edit_server", "a home header without the feature", ["Discord did not apply the home header (needs a server with the feature for it)"], ("homeHeader", picture));
        await run.LeftBehindAsync("edit_server", "that no picture was kept", kept, ("splash", null), ("banner", null), ("home_header", null));
    }

    /// <summary>
    /// The widget. Discord takes ten edits of it an hour, so there are no more than needed, and none when they cannot all be made:
    /// one that waits for the next hour ends in a time-out, and the way back to the old settings would wait as well.
    /// </summary>
    private static async Task WidgetAsync(ServerScene scene, LiveServerSettings settings, string channel)
    {
        var run = scene.Run;
        // Three edits here, and one to put it back.
        if (await TooFewEditsAsync(scene, "widget", $"/guilds/{scene.Guild}/widget", (JsonObject)settings.Before.Widget.DeepClone(), needed: 4, "ten edits of it an hour"))
        {
            run.Coverage.LeaveOut("edit_server.widget");
            return;
        }

        await run.ShowsAsync("edit_server", "widget on, with a channel", [": widget."], ("widget", new { enabled = true, channelId = channel }));
        await run.ShowsSoonAsync("get_server", "the widget that is on", [$"Widget:\n - Enabled: True, invite channel: {channel}\n - Online: "], ("include", "widget"));
        await run.ShowsAsync("edit_server", "widget off", [": widget."], ("widget", new { enabled = false }));
        await run.ShowsAsync("get_server", "the widget that is off, with its channel", [$"Widget:\n - Enabled: False, invite channel: {channel}"], ("include", "widget"));
        await run.ShowsAsync("edit_server", "the widget without a channel", [": widget."], ("widget", new { channelId = "" }));
        await run.ShowsAsync("get_server", "the widget without a channel, still off", ["Widget:\n - Enabled: False, invite channel: none"], ("include", "widget"));
    }

    /// <summary>
    /// Whether something keeps a part of the settings from being edited as often as the steps need, which the report then says. Only an
    /// edit tells how many more Discord takes, so this makes one that changes nothing.
    /// </summary>
    /// <param name="scene">What the steps share.</param>
    /// <param name="part">What the report calls the part.</param>
    /// <param name="route">Its route.</param>
    /// <param name="same">An edit that sends what is there already.</param>
    /// <param name="needed">How many edits the steps and the way back need after it.</param>
    /// <param name="limit">How many Discord takes, for the report.</param>
    private static async Task<bool> TooFewEditsAsync(ServerScene scene, string part, FormattableString route, JsonObject same, int needed, string limit)
    {
        int? left;
        try
        {
            RestRequestProperties noWait = new() { RateLimitHandling = RestRateLimitHandling.RetryGlobal };
            await RawRest.SendAsync(scene.Rest, HttpMethod.Patch, route, same, noWait, LiveStop.Token);
            left = scene.Limits?.Left(HttpMethod.Patch, route.ToString(CultureInfo.InvariantCulture));
        }
        catch (RestRateLimitedException)
        {
            left = 0;
        }
        catch (Exception e) when (LiveStop.IsFailedRequest(e))
        {
            scene.Run.Fail("edit_server", $"how many edits of the {part} Discord takes", $"The {part} is left out, because Discord did not take an edit that changes nothing: " + e.Message);
            return true;
        }

        if (left is null || left >= needed)
        {
            return false;
        }

        scene.Run.Skip("edit_server", $"the {part}: Discord takes {limit}, and {left} are left of the {needed} this needs");
        return true;
    }

    /// <summary>The welcome screen: all of it, then one part, which must leave the others as they are.</summary>
    private static async Task WelcomeScreenAsync(ServerScene scene, LiveServerSettings settings, string text, string other)
    {
        var run = scene.Run;
        if (LiveJson.Text(settings.Before.Welcome, "description") is not { } old)
        {
            // Discord does not document whether null takes the text away or leaves it, so it might not come off again.
            run.Skip("edit_server", "the welcome screen has no text, and it is not certain that a new one could be taken off again; give it a text to have it checked");
            return;
        }

        // Five edits here, and one for each of the three tries to put it back.
        if (await TooFewEditsAsync(scene, "welcome screen", $"/guilds/{scene.Guild}/welcome-screen", new JsonObject { ["description"] = old }, needed: 8, "100 edits of it a day"))
        {
            run.Coverage.LeaveOut("edit_server.welcomeScreen");
            return;
        }

        var description = LiveServerSettings.Marked(old, 140);
        string[] channels = [$"\n - Channel {text}: Read this first 👋", $"\n - Channel {other}: Then this"];
        await run.ShowsAsync(
            "edit_server", "welcome screen", [": welcome screen."],
            ("welcomeScreen", new
            {
                enabled = true,
                description,
                channels = new object[] { new { channelId = text, description = "Read this first", emojiName = "👋" }, new { channelId = other, description = "Then this" } },
            }));
        await run.ShowsAsync("get_server", "the edited welcome screen", [$"Welcome screen:\n - Description: {description}", .. channels], ("include", "welcome_screen"));
        if (IdIn(await run.CallAsync("save_expression", "an emoji for the welcome screen", ("name", "chordly_live_welcome"), ("image", LiveFiles.Png(64)))) is { } emoji)
        {
            await run.CallAsync(
                "edit_server", "welcome screen with an emoji of the server",
                ("welcomeScreen", new { channels = new object[] { new { channelId = text, description = "Read this first", emojiId = emoji } } }));
            await run.LeftBehindAsync("edit_server", "the welcome screen's emoji", scene.Get($"/guilds/{scene.Guild}/welcome-screen"), ("welcome_channels.0.emoji_id", emoji), ("description", description));
            await run.CallAsync(
                "edit_server", "the channels with plain emoji again",
                ("welcomeScreen", new { channels = new object[] { new { channelId = text, description = "Read this first", emojiName = "👋" }, new { channelId = other, description = "Then this" } } }));
            await run.RemoveAsync("delete_expression", "the emoji for the welcome screen", ("id", emoji));
        }

        await run.CallAsync("edit_server", "the welcome screen's text only", ("welcomeScreen", new { description = "Changed by the live test" }));
        await run.ShowsAsync(
            "get_server", "the welcome screen's channels after its text was changed", ["Welcome screen:\n - Description: Changed by the live test", .. channels], ("include", "welcome_screen"));
        await run.CallAsync("edit_server", "the welcome screen off", ("welcomeScreen", new { enabled = false }));
        run.Check("edit_server", "that the welcome screen is off", await IsOnAsync() == false, "The server still has its welcome screen on, or could not be read.");
        await run.ShowsAsync(
            "get_server", "the welcome screen's parts after it was switched off", ["Welcome screen:\n - Description: Changed by the live test", .. channels], ("include", "welcome_screen"));

        async Task<bool?> IsOnAsync()
            => (LiveJson.At(await run.AskDiscordAsync("edit_server", "whether the welcome screen is on", scene.Get($"/guilds/{scene.Guild}")), "features") as JsonArray)?
                .Any(feature => feature?.GetValue<string>() == "WELCOME_SCREEN_ENABLED");
    }

    /// <summary>
    /// Onboarding. Discord documents that it needs seven default channels to be switched on, but takes it with one.
    /// </summary>
    private static async Task OnboardingAsync(ServerScene scene, LiveServerSettings settings, string channel)
    {
        var run = scene.Run;
        if (LiveJson.Text(settings.Before.Onboarding, "enabled") == "true")
        {
            run.Skip("edit_server", "onboarding is on, and the people who join would see the changes; switch it off to have it checked");
            return;
        }

        await run.ShowsAsync("edit_server", "onboarding on with one channel", [": onboarding."], ("onboarding", new { enabled = true, mode = "default", defaultChannelIds = channel }));
        await run.ShowsAsync("get_server", "the onboarding that is on", [$"Onboarding:\n - Enabled: True, mode: Default, default channels: {channel}"], ("include", "onboarding"));
        await run.CallAsync("edit_server", "onboarding off", ("onboarding", new { enabled = false }));
        await run.ShowsAsync("edit_server", "onboarding mode and channels", [": onboarding."], ("onboarding", new { mode = "advanced", defaultChannelIds = channel }));
        await run.ShowsAsync("get_server", "the edited onboarding", [$"Onboarding:\n - Enabled: False, mode: Advanced, default channels: {channel}"], ("include", "onboarding"));
    }

    /// <summary>Pauses invites and direct messages for an hour, and lifts both.</summary>
    private static async Task PausesAsync(ServerScene scene)
    {
        var run = scene.Run;
        var kept = scene.Get($"/guilds/{scene.Guild}");
        var until = DateTimeOffset.UtcNow.AddHours(1);
        var time = until.ToString("o", CultureInfo.InvariantCulture);
        await run.ShowsAsync("edit_server", "pause invites and messages", [": incident actions."], ("incidentActions", new { invitesDisabledUntil = time, dmsDisabledUntil = time }));
        var paused = await run.AskDiscordAsync("edit_server", "the pauses", kept);
        run.Check("edit_server", "the pauses, as Discord has them", IsTime("invites_disabled_until") && IsTime("dms_disabled_until"), "Discord does not have both pauses with the time that was sent.");
        await run.CallAsync("edit_server", "lift the pauses", ("incidentActions", new { invitesDisabledUntil = "", dmsDisabledUntil = "" }));
        await run.LeftBehindAsync("edit_server", "that the pauses are lifted", kept, ("incidents_data.invites_disabled_until", null), ("incidents_data.dms_disabled_until", null));

        // The tool sends whole seconds.
        bool IsTime(string field)
            => DateTimeOffset.TryParse(LiveJson.Text(paused, "incidents_data." + field), CultureInfo.InvariantCulture, out var found) && (found - until).Duration() < TimeSpan.FromSeconds(2);
    }

    /// <summary>The audit log: what earlier steps did, with their reason, and each filter.</summary>
    private static async Task AuditLogAsync(ServerScene scene, string role, string? rule, string? hook)
    {
        var run = scene.Run;
        const string Tool = "get_audit_log";
        await LoggedAsync("a new role", "RoleCreate", "RoleCreate", role);
        if (!run.SkipsRoleEdit(Tool, "an edited role, by the action's number"))
        {
            await LoggedAsync("an edited role, by the action's number", "31", "RoleUpdate", role, "| changed: ");
        }

        await LoggedAsync("a nickname", "guild_user_update", "GuildUserUpdate", scene.Bot);
        await LoggedAsync("a role that was given", "GuildUserRoleUpdate", "GuildUserRoleUpdate", scene.Bot);
        await LoggedAsync("an edited server", "GuildUpdate", "GuildUpdate", scene.Server, "| changed: ");
        if (rule is not null)
        {
            await LoggedAsync("a new auto moderation rule", "AutoModerationRuleCreate", "AutoModerationRuleCreate", rule);
            await LoggedAsync("a deleted auto moderation rule", "AutoModerationRuleDelete", "AutoModerationRuleDelete", rule);
        }

        if (hook is not null)
        {
            await LoggedAsync("a new webhook", "WebhookCreate", "WebhookCreate", hook);
            await LoggedAsync("a deleted webhook", "WebhookDelete", "WebhookDelete", hook);
        }

        // Only the bot's own entries, a page at a time.
        var first = await run.ShowsAsync(Tool, "the bot's newest entry", ["Retrieved 1 audit log entries:", $"({scene.Bot}) | "], ("userId", scene.Bot), ("limit", 1));
        if (IdIn(first, NextEntries()) is not { } newest)
        {
            run.Fail(Tool, "the entries before the newest", "The answer does not say how to go on.");
            return;
        }

        // A bot that is new to the server has less than a page, so Discord itself is asked which entries it should be.
        var page = await run.AskDiscordAsync(
            Tool, "the entries before the newest, as Discord has them", scene.Get($"/guilds/{scene.Guild}/audit-logs?user_id={scene.Bot}&before={newest}&limit=100"));
        if (page is null)
        {
            return;
        }

        var ids = LiveJson.At(page, "audit_log_entries") is JsonArray listed ? listed.Select(entry => LiveJson.Text(entry, "id")).ToArray() : [];
        if (ids.Length == 0)
        {
            run.Fail(Tool, "the entries before the newest", "Discord has none, though the steps before this one leave many.");
            return;
        }

        var older = await run.ShowsAsync(Tool, "the entries before the newest", [$"Retrieved {ids.Length} audit log entries:"], ("userId", scene.Bot), ("before", newest), ("limit", 100));
        var shown = Entries().Matches(older ?? string.Empty);
        run.Check(
            Tool, "that they are older, and the bot's",
            shown.Select(entry => entry.Groups[1].Value).SequenceEqual(ids) && shown.All(entry => IsOlder(entry.Groups[1].Value, newest) && entry.Value.Contains($"({scene.Bot}) | ", StringComparison.Ordinal)),
            "They are not the entries that Discord has there, or some entry is as new as the one they should come before, or not the bot's.");

        // Something that happened more than a page ago is found only by reading on.
        var next = IdIn(older, NextEntries());
        var past = next is null ? string.Empty : await run.QuietAsync(Tool, ("userId", scene.Bot), ("before", next), ("limit", 100));
        var old = Entries().Matches(past).FirstOrDefault(entry => entry.Groups[2].Success && entry.Groups[2].Value != scene.Bot && entry.Groups[2].Value != scene.Server);
        if (old is null)
        {
            run.Skip(Tool, "the log has no entry that is more than a page old, so no target was looked for that far back");
            return;
        }

        await run.ShowsAsync(Tool, "a target further back than one page", [$"- {old.Groups[1].Value} | "], ("targetId", old.Groups[2].Value), ("limit", 100));

        Task LoggedAsync(string step, string action, string shown, string target, string also = "")
            => run.ShowsSoonAsync(
                Tool, step + ", with its reason", target == scene.Server ? [$" | {shown} | target ", also, "| reason: " + LiveReason] : [$" | {shown} | target {target}", also, "| reason: " + LiveReason],
                ("userId", scene.Bot), ("actionType", action), ("targetId", target), ("limit", 100));

        static bool IsOlder(string id, string than) => ulong.Parse(id, CultureInfo.InvariantCulture) < ulong.Parse(than, CultureInfo.InvariantCulture);
    }

    /// <summary>One entry of the audit log, with its ID and its target.</summary>
    [GeneratedRegex(@"^- (\d{15,21}) \| .*?(?:\| target (\d{15,21}).*)?$", RegexOptions.Multiline)]
    private static partial Regex Entries();

    [GeneratedRegex(@"pass before=(\d{15,21})")]
    private static partial Regex NextEntries();

    /// <summary>Where a webhook's message was posted.</summary>
    [GeneratedRegex(@" in channel (\d{15,21})")]
    private static partial Regex PostedIn();
}
