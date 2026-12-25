using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Configuration;
using Chordly.Hosting.Settings;
using Chordly.Images;
using NetCord;
using NetCord.Rest;

namespace Chordly.Hosting.Setup;

/// <summary>
/// Looks at a setup as a whole and says what is wrong with it (R-119): the token, the intents, which servers the bot is in, and
/// whether its permissions and role position cover the tools being offered. It only reads from Discord.
/// </summary>
internal sealed class Doctor(RestClient rest, ChordlyOptions options, AccessPolicy policy, ToolFilter filter, TextWriter output)
{
    /// <summary>The most servers looked into, so a bot in very many does not make a very long report.</summary>
    internal const int MaxServers = 10;

    private const int MaxNamed = 4;

    /// <summary>The permissions that act on a member or a role, where Discord also compares role positions.</summary>
    private const Permissions Ranked = Permissions.ManageRoles | Permissions.KickUsers | Permissions.BanUsers | Permissions.ModerateUsers | Permissions.ManageNicknames;

    private int _problems;

    private int _warnings;

    /// <summary>Runs every check and writes the report.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>0 when nothing is wrong, 1 when something is.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        await output.WriteLineAsync(BuildInfo.Text);

        await PicturesAsync();

        var offered = Offered();
        if (await SignInAsync(cancellationToken) is { } me)
        {
            await IntentsAsync(offered, cancellationToken);
            await ServersAsync(new UserId(me.Id), offered, cancellationToken);
        }

        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"Result: {_problems} problem(s), {_warnings} warning(s). Nothing was changed."));
        return _problems == 0 ? 0 : 1;
    }

    /// <summary>Checks the pictures the server would set on the bot when it starts.</summary>
    /// <returns>A task that finishes when the lines are written.</returns>
    private async Task PicturesAsync()
    {
        if (options.Identity.ApplyOnStartup)
        {
            await PictureAsync("CHORDLY_BOT_AVATAR_PATH", options.Identity.AvatarPath);
            await PictureAsync("CHORDLY_BOT_BANNER_PATH", options.Identity.BannerPath);
        }
    }

    /// <summary>Loads one picture the way the server does.</summary>
    /// <param name="setting">The variable that names it.</param>
    /// <param name="path">The file, or null when none is set.</param>
    /// <returns>A task that finishes when the line is written.</returns>
    private async Task PictureAsync(string setting, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            ImageLoader.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await ProblemAsync($"Bot picture ({setting}): {ex.Message}");
        }
    }

    /// <summary>The link that gives the bot what the offered tools always need, on top of what its own role already holds.</summary>
    /// <param name="me">The bot's user ID, which is its application ID.</param>
    /// <param name="offered">The offered tools.</param>
    /// <param name="own">What the bot's own role holds; authorising again replaces it, so it is asked for too.</param>
    /// <param name="guildId">The server, or null to let the person choose.</param>
    /// <returns>The authorize URL.</returns>
    private string InviteLink(UserId me, List<ToolPermissions> offered, Permissions own, GuildId? guildId)
    {
        var permissions = own;
        foreach (var tool in offered)
        {
            permissions |= tool.Required;
        }

        return PermissionCatalog.InviteUrl(
            me.ToString(CultureInfo.InvariantCulture), permissions, guildId?.ToString(CultureInfo.InvariantCulture), options.Commands.Enabled);
    }

    /// <summary>The tools the settings offer to a client.</summary>
    /// <returns>Those tools.</returns>
    private List<ToolPermissions> Offered()
    {
        List<ToolPermissions> offered = [];
        foreach (var tool in PermissionCatalog.All)
        {
            if (filter.Allows(tool.Tool))
            {
                offered.Add(tool);
            }
        }

        return offered;
    }

    /// <summary>Checks the token by asking Discord whose it is.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The bot, or null when the token does not work or Discord cannot be reached.</returns>
    private async Task<CurrentUser?> SignInAsync(CancellationToken cancellationToken)
    {
        try
        {
            var me = await rest.GetCurrentUserAsync(cancellationToken: cancellationToken);
            await OkAsync($"Token: signed in as bot '{me.Username}' ({me.Id}).");
            return me;
        }
        catch (RestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            await ProblemAsync("Token: Discord rejected it (wrong, reset or revoked). Create a new one on the Bot page of the Developer Portal.");
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or TaskCanceledException)
        {
            await ProblemAsync($"Token: Discord could not be reached to check it: {ex.Message}");
        }

        return null;
    }

    /// <summary>Checks the two privileged intents that the offered tools can need.</summary>
    /// <param name="offered">The offered tools.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when the lines are written.</returns>
    private async Task IntentsAsync(List<ToolPermissions> offered, CancellationToken cancellationToken)
    {
        ApplicationFlags flags;
        try
        {
            var application = await rest.GetCurrentApplicationAsync(cancellationToken: cancellationToken);
            flags = application.Flags ?? 0;
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or TaskCanceledException)
        {
            await WarningAsync($"Intents: could not be read: {ex.Message}");
            return;
        }

        if (offered.Exists(static t => t.Group == "Messages"))
        {
            if ((flags & (ApplicationFlags.GatewayMessageContent | ApplicationFlags.GatewayMessageContentLimited)) != 0)
            {
                await OkAsync("Message Content intent: on.");
            }
            else
            {
                await WarningAsync("Message Content intent: off. Discord hides the text of other people's messages, so reading and searching look empty.");
            }
        }

        if (offered.Exists(static t => t.Tool == "get_members"))
        {
            if ((flags & (ApplicationFlags.GatewayGuildUsers | ApplicationFlags.GatewayGuildUsersLimited)) != 0)
            {
                await OkAsync("Server Members intent: on.");
            }
            else
            {
                await WarningAsync("Server Members intent: off. get_members can still search by name, but it cannot list members.");
            }
        }
    }

    /// <summary>Finds the servers the bot is in and looks into each one the settings let it act in.</summary>
    /// <param name="me">The bot's user ID.</param>
    /// <param name="offered">The offered tools.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when the lines are written.</returns>
    private async Task ServersAsync(UserId me, List<ToolPermissions> offered, CancellationToken cancellationToken)
    {
        List<RestGuild> joined;
        try
        {
            joined = await rest.GetCurrentUserGuildsAsync(new GuildsPaginationProperties { BatchSize = 200 }).ToListAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or TaskCanceledException)
        {
            await ProblemAsync($"Servers: could not be listed: {ex.Message}");
            return;
        }

        if (joined.Count == 0)
        {
            await ProblemAsync($"Servers: the bot is in none. This link adds it with what the offered tools need: {InviteLink(me, offered, 0, null)}");
            return;
        }

        await OkAsync(string.Create(CultureInfo.InvariantCulture, $"Servers: the bot is in {joined.Count}."));

        var hasDefault = SnowflakeParser.TryParse(options.DefaultGuildId, out var defaultGuild);
        if (hasDefault && !joined.Exists(g => g.Id == defaultGuild))
        {
            await ProblemAsync($"Default server {defaultGuild.ToString(CultureInfo.InvariantCulture)} (CHORDLY_DISCORD_GUILD_ID): the bot is not in it.");
        }

        foreach (var listed in policy.ListedServers)
        {
            if (!joined.Exists(g => g.Id == listed.Value) && !(hasDefault && listed.Value == defaultGuild))
            {
                await ProblemAsync($"Allowed server {listed.ToString(CultureInfo.InvariantCulture)} (CHORDLY_ALLOWED_GUILD_IDS): the bot is not in it.");
            }
        }

        // With a list, those servers; otherwise the default server, or every one when no default narrows it down.
        var wanted = joined.FindAll(g => policy.LimitsServers ? policy.AllowsServer(new GuildId(g.Id)) : !hasDefault || g.Id == defaultGuild);
        // The default server first, so the limit below never leaves it out.
        if (hasDefault && wanted.FindIndex(g => g.Id == defaultGuild) is var at and > 0)
        {
            var first = wanted[at];
            wanted.RemoveAt(at);
            wanted.Insert(0, first);
        }

        for (var i = 0; i < wanted.Count && i < MaxServers; i++)
        {
            await ServerAsync(new GuildId(wanted[i].Id), wanted[i].Name, me, offered, cancellationToken);
        }

        if (wanted.Count > MaxServers)
        {
            await NoteAsync(string.Create(CultureInfo.InvariantCulture, $"Only the first {MaxServers} of {wanted.Count} servers were looked into. To check a particular one, make it the default server (CHORDLY_DISCORD_GUILD_ID)."));
        }
    }

    /// <summary>Checks the bot's permissions and role position in one server against the offered tools.</summary>
    /// <param name="guildId">The server.</param>
    /// <param name="name">The server's name.</param>
    /// <param name="me">The bot's user ID.</param>
    /// <param name="offered">The offered tools.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when the lines are written.</returns>
    private async Task ServerAsync(GuildId guildId, string name, UserId me, List<ToolPermissions> offered, CancellationToken cancellationToken)
    {
        await output.WriteLineAsync($"Server '{name}' ({guildId.ToString(CultureInfo.InvariantCulture)})");

        RestGuild guild;
        GuildUser member;
        try
        {
            guild = await rest.GetGuildAsync(guildId.Value, cancellationToken: cancellationToken);
            member = await rest.GetGuildUserAsync(guildId.Value, me.Value, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is RestException or HttpRequestException or TaskCanceledException)
        {
            await ProblemAsync($"It could not be read: {(ex is RestException refused ? DiscordErrors.Describe(refused) : ex.Message)}");
            return;
        }

        var held = guild.Roles.TryGetValue(guildId.Value, out var everyone) ? everyone.Permissions : 0;
        Role? top = null;
        Permissions own = 0;
        foreach (var roleId in member.RoleIds)
        {
            if (guild.Roles.TryGetValue(roleId, out var role))
            {
                held |= role.Permissions;
                if (role.Managed)
                {
                    // Discord made this role for the bot: it is the one that authorising again replaces.
                    own |= role.Permissions;
                }
                if (top is null || role.Position > top.Position)
                {
                    top = role;
                }
            }
        }

        if (member.TimeOutUntil is { } until && until > DateTimeOffset.UtcNow && (held & Permissions.Administrator) == 0)
        {
            await ProblemAsync(string.Create(
                CultureInfo.InvariantCulture, $"The bot is timed out until {until.UtcDateTime:yyyy-MM-dd HH:mm} UTC, so it can only view channels and read message history."));
        }

        await PermissionsAsync(held, offered, InviteLink(me, offered, own, guildId));
        await PositionAsync(guild, top, offered);
    }

    /// <summary>Compares what the bot holds with what the offered tools need.</summary>
    /// <param name="held">The bot's permissions in the server, before any channel's own settings.</param>
    /// <param name="offered">The offered tools.</param>
    /// <param name="link">The link that adds what is missing.</param>
    /// <returns>A task that finishes when the lines are written.</returns>
    private async Task PermissionsAsync(Permissions held, List<ToolPermissions> offered, string link)
    {
        if ((held & Permissions.Administrator) != 0)
        {
            await WarningAsync("Permissions: the bot holds Administrator, which covers everything. Chordly never needs it; give it only what the tools use.");
            return;
        }

        Permissions required = 0;
        Permissions optional = 0;
        foreach (var tool in offered)
        {
            required |= tool.Required;
            optional |= tool.Optional;
        }

        var missing = required & ~held;
        if (missing == 0)
        {
            await OkAsync(string.Create(CultureInfo.InvariantCulture, $"Permissions: every one the {offered.Count} offered tool(s) always need. A channel can still take some away."));
        }
        else
        {
            foreach (var label in PermissionCatalog.Labels(missing))
            {
                await ProblemAsync($"Permission missing: {label}. Needed by {Needing(offered, label)}.");
            }

            await NoteAsync($"Add them to the bot's role, or open this link. It asks for what the offered tools always need and keeps what the bot's own role holds: {link}");
        }

        var extra = PermissionCatalog.Labels(optional & ~held & ~required);
        if (extra.Count > 0)
        {
            await NoteAsync($"Some uses of some tools also need: {string.Join(", ", extra)}. See docs/PERMISSIONS.md.");
        }
    }

    /// <summary>The offered tools that always need a permission, by name.</summary>
    /// <param name="offered">The offered tools.</param>
    /// <param name="label">The permission as the Developer Portal shows it.</param>
    /// <returns>Up to a few names, and how many more there are.</returns>
    private static string Needing(List<ToolPermissions> offered, string label)
    {
        var tools = offered.FindAll(t => PermissionCatalog.Labels(t.Required).Contains(label));
        var named = string.Join(", ", tools.Take(MaxNamed).Select(static t => t.Tool));
        return tools.Count > MaxNamed ? string.Create(CultureInfo.InvariantCulture, $"{named} and {tools.Count - MaxNamed} more") : named;
    }

    /// <summary>Says which roles stand above the bot's, where a tool that changes members or roles is offered.</summary>
    /// <param name="guild">The server.</param>
    /// <param name="top">The bot's highest role, or null when it has none.</param>
    /// <param name="offered">The offered tools.</param>
    /// <returns>A task that finishes when the lines are written.</returns>
    private async Task PositionAsync(RestGuild guild, Role? top, List<ToolPermissions> offered)
    {
        // Reading is not limited by role position, although some read tools name these permissions.
        if (!offered.Exists(static t => !t.ReadOnly && ((t.Required | t.Optional) & Ranked) != 0))
        {
            return;
        }

        if (top is null)
        {
            await ProblemAsync("Role position: the bot has no role of its own, so it cannot manage roles, or kick, ban, time out or rename anyone. Give it a role.");
            return;
        }

        var above = guild.Roles.Values.Where(r => r.Id != guild.Id && r.Position > top.Position).OrderByDescending(static r => r.Position).ToList();
        if (above.Count == 0)
        {
            await OkAsync($"Role position: '{top.Name}' is the highest role.");
            return;
        }

        var named = string.Join(", ", above.Take(MaxNamed).Select(static r => r.Name));
        var more = above.Count > MaxNamed ? string.Create(CultureInfo.InvariantCulture, $" and {above.Count - MaxNamed} more") : string.Empty;
        await NoteAsync($"Role position: the bot cannot manage these roles, or moderate their members, because they are above its role '{top.Name}': {named}{more}.");
    }

    /// <summary>Writes a check that passed.</summary>
    /// <param name="text">What was found.</param>
    /// <returns>A task that finishes when the line is written.</returns>
    private Task OkAsync(string text) => output.WriteLineAsync($"  ok       {text}");

    /// <summary>Writes something worth knowing that is not wrong.</summary>
    /// <param name="text">What to know.</param>
    /// <returns>A task that finishes when the line is written.</returns>
    private Task NoteAsync(string text) => output.WriteLineAsync($"  note     {text}");

    /// <summary>Writes something that makes part of the server work less well, and counts it.</summary>
    /// <param name="text">What was found.</param>
    /// <returns>A task that finishes when the line is written.</returns>
    private Task WarningAsync(string text)
    {
        _warnings++;
        return output.WriteLineAsync($"  warning  {text}");
    }

    /// <summary>Writes something that is wrong, and counts it.</summary>
    /// <param name="text">What was found.</param>
    /// <returns>A task that finishes when the line is written.</returns>
    private Task ProblemAsync(string text)
    {
        _problems++;
        return output.WriteLineAsync($"  PROBLEM  {text}");
    }
}
