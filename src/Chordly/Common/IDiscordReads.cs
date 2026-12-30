namespace Chordly.Common;

/// <summary>
/// The reads behind <c>get_server</c>, the role names of <c>get_channel</c> and a page of <c>get_members</c>, with nothing of the
/// Discord library in their shapes: Chordly's IDs in, Discord's JSON or plain text out (R-030). The caller disposes each answer.
/// Failures are not yet the interface's own: the callers expect NetCord's <c>RestException</c> for a refused or failed request,
/// which is what names the missing permission, and a <c>JsonException</c> for an answer with no body.
/// </summary>
public interface IDiscordReads
{
    /// <summary>A server, with its approximate member counts.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's answer.</returns>
    ValueTask<PooledJson> ServerAsync(GuildId guild, CancellationToken cancellationToken);

    /// <summary>A server's channels, threads not included.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's list.</returns>
    ValueTask<PooledJson> ChannelsAsync(GuildId guild, CancellationToken cancellationToken);

    /// <summary>A server's roles.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's list.</returns>
    ValueTask<PooledJson> RolesAsync(GuildId guild, CancellationToken cancellationToken);

    /// <summary>One page of a server's members, in order of ID.</summary>
    /// <param name="guild">ID of the server.</param>
    /// <param name="limit">How many to ask for, at most 1000.</param>
    /// <param name="after">Only members with an ID after this one, or null.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Discord's list.</returns>
    ValueTask<PooledJson> MembersAsync(GuildId guild, int limit, UserId? after, CancellationToken cancellationToken);

    /// <summary>A user's username.</summary>
    /// <param name="user">ID of the user.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The username.</returns>
    ValueTask<string> UsernameAsync(UserId user, CancellationToken cancellationToken);
}
