using Chordly.Access;
using Chordly.Configuration;
using Chordly.Images;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Identity;

/// <summary>
/// Applies the configured custom identity (nickname, bio, avatar, banner) to the default server at startup. A nickname or bio
/// stored for that server wins over the configured one.
/// A failure is reported on the log writer and never stops the server.
/// </summary>
internal sealed class IdentityApplier(RestClient rest, IdentityStore store, TextWriter log)
{
    /// <summary>Sets the bot's nickname, bio, avatar and banner in a server from the configuration when that is switched on; what was chosen in the server comes first. A failure is written to the console.</summary>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="identity">The configured identity.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task ApplyAsync(GuildId guildId, BotIdentityOptions identity, CancellationToken cancellationToken)
    {
        if (!identity.ApplyOnStartup)
        {
            return;
        }

        try
        {
            // What was chosen in the server (with /botname or a tool) beats the operator's default.
            var chosen = store.Get(guildId);
            var nickname = chosen?.Nickname ?? identity.Nickname;
            var bio = chosen?.Bio ?? identity.Bio;
            var avatar = string.IsNullOrWhiteSpace(identity.AvatarPath) ? (NetCord.Rest.ImageProperties?)null : ImageLoader.Load(identity.AvatarPath);
            var banner = string.IsNullOrWhiteSpace(identity.BannerPath) ? (NetCord.Rest.ImageProperties?)null : ImageLoader.Load(identity.BannerPath);

            await rest.ModifyCurrentGuildUserAsync(
                guildId.Value,
                options =>
                {
                    options.Nickname = nickname;
                    options.Bio = bio;
                    options.Avatar = avatar;
                    options.Banner = banner;
                },
                cancellationToken: cancellationToken);

            await log.WriteLineAsync($"Applied the configured bot identity to server {guildId}.");
        }
        catch (McpException ex)
        {
            // Refused before it reached Discord, as in preview mode.
            await log.WriteLineAsync($"WARNING: the bot identity was not applied: {ex.Message}");
        }
        catch (RestException ex)
        {
            await log.WriteLineAsync($"WARNING: could not apply the bot identity: {DiscordErrors.Describe(ex)}");
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            await log.WriteLineAsync($"WARNING: could not apply the bot identity: {ex.Message}");
        }
    }
}
