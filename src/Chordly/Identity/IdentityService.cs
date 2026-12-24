using System.Globalization;
using Chordly.Access;
using Chordly.Common;
using Chordly.Images;
using ModelContextProtocol;
using NetCord.Rest;

namespace Chordly.Identity;

/// <summary>
/// Changes the bot's per-server name and bio on Discord and remembers the choice in the <see cref="IdentityStore"/>.
/// The identity tools and the <c>/botname</c> command both go through here, so they cannot disagree.
/// </summary>
public sealed class IdentityService(RestClient rest, IdentityStore store, AccessPolicy access)
{
    public const int MaxNicknameLength = 32;
    public const int MaxBioLength = 190;

    // The tool methods whose permission notes a Discord refusal should show (see PermissionCatalog).
    private static class ToolName
    {
        public const string SetNickname = "EditBotIdentity";
        public const string SetBio = "EditBotIdentity";
        public const string SetAvatar = "EditBotIdentity";
    }

    /// <summary>Checks a nickname (empty is allowed and means "reset") and returns it trimmed.</summary>
    /// <param name="nickname">The requested nickname.</param>
    /// <returns>The trimmed nickname; empty text means "use the bot's own name".</returns>
    public static string ValidateNickname(string? nickname)
    {
        var value = (nickname ?? string.Empty).Trim();
        if (value.Length > MaxNicknameLength)
        {
            throw new McpException($"nickname is {value.Length} characters; Discord allows at most {MaxNicknameLength}.");
        }

        return HasControlCharacter(value) ? throw new McpException("nickname must not contain control characters or line breaks.") : value;
    }

    /// <summary>Trims a bio and checks its length.</summary>
    /// <param name="bio">The requested bio.</param>
    /// <returns>The trimmed bio; empty text clears it.</returns>
    public static string ValidateBio(string? bio)
    {
        var value = (bio ?? string.Empty).Trim();
        return value.Length > MaxBioLength
            ? throw new McpException($"bio is {value.Length} characters; Discord allows at most {MaxBioLength}.")
            : value;
    }

    /// <summary>
    /// Sets (or, when empty, resets) the nickname. The change is made on Discord first and only then kept, so a refusal from
    /// Discord leaves the stored identity as it was. Returns the nickname Discord now shows and whether the choice was kept.
    /// </summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="nickname">The new nickname.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The nickname Discord now shows and whether it was written to the identity store.</returns>
    public async Task<(string? Nickname, bool Remembered)> SetNicknameAsync(GuildId guild, string nickname, string? reason, CancellationToken cancellationToken)
    {
        var member = await DiscordErrors.RunAsync(
            () => rest.ModifyCurrentGuildUserAsync(guild.Value, options => options.Nickname = nickname, ToolArguments.Reason(reason), cancellationToken),
            ToolName.SetNickname);

        var remembered = Remember(guild, current => new StoredIdentity(nickname.Length == 0 ? null : nickname, current?.Bio));
        return (member.Nickname, remembered);
    }

    /// <summary>Sets the bot's bio in a server and remembers it.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="bio">The new bio; empty clears it.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when the bio was written to the identity store.</returns>
    public async Task<bool> SetBioAsync(GuildId guild, string bio, string? reason, CancellationToken cancellationToken)
    {
        await DiscordErrors.RunAsync(
            () => rest.ModifyCurrentGuildUserAsync(guild.Value, options => options.Bio = bio, ToolArguments.Reason(reason), cancellationToken),
            ToolName.SetBio);

        return Remember(guild, current => new StoredIdentity(current?.Nickname, bio.Length == 0 ? null : bio));
    }

    /// <summary>Sets the bot's server avatar and/or banner. Discord keeps these, so nothing is stored here.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="avatar">The new avatar, or a picture that was not given.</param>
    /// <param name="banner">The new banner, or a picture that was not given.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that finishes when Discord has accepted the change.</returns>
    internal async Task SetPicturesAsync(GuildId guild, Picture avatar, Picture banner, CancellationToken cancellationToken)
        => await DiscordErrors.RunAsync(
            () => rest.ModifyCurrentGuildUserAsync(
                guild.Value,
                options =>
                {
                    options.Avatar = avatar.ForNetCord;
                    options.Banner = banner.ForNetCord;
                },
                properties: null,
                cancellationToken),
            ToolName.SetAvatar);

    /// <summary>Back to the account name, and the bio cleared if one had been set through the bot. Forgets the server's entry.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="reason">Reason for the audit log.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when the stored identity was forgotten as well.</returns>
    public async Task<bool> ResetAsync(GuildId guild, string? reason, CancellationToken cancellationToken)
    {
        var hadBio = store.Get(guild)?.Bio is not null;
        await DiscordErrors.RunAsync(
            () => rest.ModifyCurrentGuildUserAsync(
                guild.Value,
                options =>
                {
                    options.Nickname = string.Empty;
                    if (hadBio)
                    {
                        options.Bio = string.Empty;
                    }
                },
                ToolArguments.Reason(reason),
                cancellationToken),
            ToolName.SetNickname);

        return Remember(guild, static _ => null);
    }

    /// <summary>
    /// Puts every stored identity back on Discord when the nickname there differs. Used at startup when
    /// <c>Discord:Commands:EnforceIdentity</c> is on. A server that cannot be reached (the bot left, a permission is gone) is skipped
    /// and reported through <paramref name="log"/>.
    /// </summary>
    /// <param name="log">Receives one line for each server that was changed or skipped.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>How many servers had their identity put back.</returns>
    public async Task<int> EnforceAsync(Func<string, Task> log, CancellationToken cancellationToken)
    {
        var applied = 0;
        var me = await rest.GetCurrentUserAsync(cancellationToken: cancellationToken);
        foreach (var (guild, wanted) in store.All())
        {
            // A name stored before the server list was set is left alone.
            if (!access.AllowsServer(guild))
            {
                continue;
            }

            try
            {
                var member = await rest.GetGuildUserAsync(guild.Value, me.Id, cancellationToken: cancellationToken);
                var nicknameDrifted = wanted.Nickname is not null && !string.Equals(member.Nickname, wanted.Nickname, StringComparison.Ordinal);
                if (!nicknameDrifted && wanted.Bio is null)
                {
                    continue;
                }

                await rest.ModifyCurrentGuildUserAsync(
                    guild.Value,
                    options =>
                    {
                        if (nicknameDrifted)
                        {
                            options.Nickname = wanted.Nickname;
                        }

                        if (wanted.Bio is not null)
                        {
                            options.Bio = wanted.Bio;
                        }
                    },
                    new RestRequestProperties { AuditLogReason = "Restoring the stored bot identity at startup" },
                    cancellationToken);
                applied++;
            }
            catch (McpException ex)
            {
                await log($"WARNING: the identity in server {guild.ToString(CultureInfo.InvariantCulture)} was not restored: {ex.Message}");
            }
            catch (RestException ex)
            {
                await log($"WARNING: could not restore the identity in server {guild.ToString(CultureInfo.InvariantCulture)}: {DiscordErrors.Describe(ex)}");
            }
        }

        return applied;
    }

    /// <summary>Changes the stored identity of a server; a file problem is not an error because the change on Discord has already happened.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="change">Receives the stored identity (or null) and returns the new one (or null to forget it).</param>
    /// <returns>True when the store was written.</returns>
    private bool Remember(GuildId guild, Func<StoredIdentity?, StoredIdentity?> change)
    {
        try
        {
            store.Update(guild, change);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether the text contains a control character, which Discord refuses in a nickname.</summary>
    /// <param name="value">The text to check.</param>
    /// <returns>True when one is found.</returns>
    private static bool HasControlCharacter(string value)
    {
        foreach (var c in value)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }
}
