using System.ComponentModel;
using System.Globalization;
using System.Text;
using Chordly.Access;
using Chordly.Common;
using Chordly.Identity;
using Chordly.Images;
using ModelContextProtocol.Server;
using ModelContextProtocol;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tools.Identity;

/// <summary>
/// The bot's own identity. Like the larger bots (Carl-bot, Dyno), the bot can present a custom name in each server:
/// a per-server nickname and bio. Avatar and banner are set only from operator configuration, never from tool
/// arguments, so a prompt cannot make the server read local files or fetch URLs.
/// </summary>
[McpServerToolType]
[ToolGroup("Identity")]
public sealed class IdentityTools(RestClient rest, GuildResolver guilds, IdentityService identity, AccessPolicy access)
{
    private const int MaxServers = 200;

    private const string NotRemembered = " The change is live, but it could not be saved to the identity store (check Discord:DataDirectory is writable), so a restart will not restore it.";

    /// <summary>Reads the comma-separated extra sections of <c>get_bot_identity</c> and refuses a word that names none.</summary>
    /// <param name="include">The comma-separated names, or null.</param>
    /// <returns>Whether the server list and the application details were asked for.</returns>
    private static (bool Servers, bool Application) ParseExtras(string? include)
    {
        bool servers = false, application = false;
        foreach (var word in ToolArguments.EnumerateWords(include))
        {
            if (ToolArguments.Choice(word, nameof(include), ("servers", true), ("application", false)))
            {
                servers = true;
            }
            else
            {
                application = true;
            }
        }

        return (servers, application);
    }

    /// <summary>
    /// Show how the bot appears: its account name and ID, and its nickname in a server. Add include (comma-separated) servers to list the
    /// servers the bot is in, and application for its application details
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="include">Extra sections, comma-separated: servers, application</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "get_bot_identity", Title = "Get bot identity", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions]
    [Description("Show how the bot appears: its account name and ID, and its nickname in a server. Add include (comma-separated) servers to list the servers the bot is in, and application for its application details")]
    public async Task<string> GetBotIdentity(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("Extra sections, comma-separated: servers, application")] string? include = null,
        CancellationToken cancellationToken = default)
    {
        var (includeServers, includeApplication) = ParseExtras(include);
        var me = await DiscordErrors.RunAsync(() => rest.GetCurrentUserAsync(cancellationToken: cancellationToken));
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"Account name: {me.Username}\nID: {me.Id}\nGlobal name: {me.GlobalName ?? "none"}");

        if (!string.IsNullOrWhiteSpace(guildId) || guilds.TryResolve(out _))
        {
            var guild = guilds.Resolve(guildId);
            var member = await DiscordErrors.RunAsync(() => rest.GetGuildUserAsync(guild.Value, me.Id, cancellationToken: cancellationToken));
            sb.Append(CultureInfo.InvariantCulture, $"\nNickname in server {guild}: {member.Nickname ?? "none (shows the account name)"}");
        }

        if (includeServers)
        {
            var servers = await DiscordErrors.RunAsync(async () => await rest.GetCurrentUserGuildsAsync(new GuildsPaginationProperties { BatchSize = 200 }).Where(server => access.AllowsServer(new GuildId(server.Id))).Take(MaxServers).ToListAsync(cancellationToken), nameof(GetBotIdentity));
            sb.Append(CultureInfo.InvariantCulture, $"\n\nServers ({servers.Count}{(servers.Count >= MaxServers ? " or more" : string.Empty)}):");
            foreach (var server in servers)
            {
                sb.Append(CultureInfo.InvariantCulture, $"\n- {server.Name} (ID: {server.Id}){(server.IsOwner ? " [owner]" : string.Empty)}");
            }
        }

        if (includeApplication)
        {
            var app = await DiscordErrors.RunAsync(() => rest.GetCurrentBotApplicationInformationAsync(cancellationToken: cancellationToken), nameof(GetBotIdentity));
            sb.Append(CultureInfo.InvariantCulture, $"\n\nApplication: {app.Name} (ID: {app.Id})\n - Description: {(string.IsNullOrWhiteSpace(app.Description) ? "none" : app.Description)}\n - Public bot: {app.BotPublic?.ToString() ?? "unknown"}, owner: {app.Owner?.Username ?? app.Team?.Name ?? "unknown"}");
            if (app.ApproximateGuildCount is { } count)
            {
                sb.Append(CultureInfo.InvariantCulture, $"\n - Approximate servers: {count}");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Change how the bot appears in one server (like a custom bot name): its nickname (empty resets to the account name) and/or its
    /// profile bio (max 190 characters, empty clears; experimental, Discord's per-server bot profile API is new), its avatar and its
    /// banner in this server (base64, a data URI or an https address; empty removes one). Nickname and bio are remembered across restarts
    /// </summary>
    /// <param name="guildId">Discord server ID (optional if a default server is configured)</param>
    /// <param name="nickname">New nickname (max 32 characters); empty to reset</param>
    /// <param name="bio">Bio text (max 190 characters); empty to clear</param>
    /// <param name="avatar">The bot's picture in this server: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty goes back to the account's picture</param>
    /// <param name="banner">The bot's profile banner in this server. Same kinds of value as avatar. Empty removes it</param>
    /// <param name="reason">Reason for the audit log (nickname)</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "edit_bot_identity", Title = "Edit bot identity", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [RequiresDiscordPermissions(Permissions.ChangeNickname, When = "Change Nickname is needed to set the nickname; changing only the bio needs no permission")]
    [Description("Change how the bot appears in one server (like a custom bot name): its nickname (empty resets to the account name) and/or its profile bio (max 190 characters, empty clears; experimental, Discord's per-server bot profile API is new), its avatar and its banner in this server (base64, a data URI or an https address; empty removes one). Nickname and bio are remembered across restarts")]
    public async Task<string> EditBotIdentity(
        [Description("Discord server ID (optional if a default server is configured)")] string? guildId = null,
        [Description("New nickname (max 32 characters); empty to reset")] string? nickname = null,
        [Description("Bio text (max 190 characters); empty to clear")] string? bio = null,
        [Description("The bot's picture in this server: base64, a data URI or an https address (PNG, JPEG or GIF, up to 8 MB). Empty goes back to the account's picture")] string? avatar = null,
        [Description("The bot's profile banner in this server. Same kinds of value as avatar. Empty removes it")] string? banner = null,
        [Description("Reason for the audit log (nickname)")] string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var guild = guilds.Resolve(guildId);
        if (nickname is null && bio is null && avatar is null && banner is null)
        {
            throw new McpException("Nothing to change: give a nickname, a bio, an avatar or a banner.");
        }

        var newNickname = nickname is null ? null : IdentityService.ValidateNickname(nickname);
        var newBio = bio is null ? null : IdentityService.ValidateBio(bio);
        var newAvatar = await PictureInput.LoadAsync(avatar, nameof(avatar), "bot avatars", cancellationToken);
        var newBanner = await PictureInput.LoadAsync(banner, nameof(banner), "bot banners", cancellationToken);
        var server = guild.ToString(CultureInfo.InvariantCulture);
        var lines = new List<string>(4);
        var remembered = true;

        if (newNickname is not null)
        {
            var (shown, kept) = await identity.SetNicknameAsync(guild, newNickname, reason, cancellationToken);
            remembered &= kept;
            lines.Add(string.IsNullOrEmpty(shown)
                ? $"The bot's nickname in server {server} was reset; it now shows its account name."
                : $"The bot's nickname in server {server} is now '{shown}'.");
        }

        if (newBio is not null)
        {
            remembered &= await identity.SetBioAsync(guild, newBio, reason: null, cancellationToken);
            lines.Add(newBio.Length == 0 ? $"The bot's bio in server {server} was cleared." : $"The bot's bio in server {server} was updated.");
        }

        if (newAvatar.Given || newBanner.Given)
        {
            await identity.SetPicturesAsync(guild, newAvatar, newBanner, cancellationToken);
            if (newAvatar.Given)
            {
                lines.Add(newAvatar.Image.Data.IsEmpty ? $"The bot's avatar in server {server} was removed." : $"The bot's avatar in server {server} was updated.");
            }

            if (newBanner.Given)
            {
                lines.Add(newBanner.Image.Data.IsEmpty ? $"The bot's banner in server {server} was removed." : $"The bot's banner in server {server} was updated.");
            }
        }

        var text = string.Join('\n', lines);
        return remembered ? text : text + NotRemembered;
    }

    /// <summary>
    /// Make the bot leave a server. It stays out until someone with Manage Server there invites it again. guildId is required here: no
    /// default server is used
    /// </summary>
    /// <param name="guildId">ID of the server to leave</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The text the model reads.</returns>
    [McpServerTool(Name = "leave_server", Title = "Leave server", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [RequiresDiscordPermissions]
    [Description("Make the bot leave a server. It stays out until someone with Manage Server there invites it again. guildId is required here: no default server is used")]
    public async Task<string> LeaveServer(
        [Description("ID of the server to leave")] string guildId,
        CancellationToken cancellationToken = default)
    {
        var guild = GuildId.Require(guildId, nameof(guildId));
        var name = await DiscordErrors.RunAsync(async () =>
        {
            var found = await rest.GetGuildAsync(guild.Value, cancellationToken: cancellationToken);
            await rest.LeaveGuildAsync(guild.Value, cancellationToken: cancellationToken);
            return found.Name;
        });

        return $"The bot left server **{name}** (ID: {guild.ToString(CultureInfo.InvariantCulture)}).";
    }
}
