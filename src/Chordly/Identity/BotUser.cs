using NetCord.Rest;

namespace Chordly.Identity;

/// <summary>
/// The bot's own user ID, fetched once and kept. Tools that must tell "this is the bot" (nickname changes, permission
/// overwrites) used to make a Discord call for it every time.
/// </summary>
public sealed class BotUser(RestClient rest)
{
    private ulong _id;

    /// <summary>The bot's own user ID, asked from Discord once and then remembered.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The bot's user ID.</returns>
    public async ValueTask<UserId> IdAsync(CancellationToken cancellationToken)
    {
        var id = Volatile.Read(ref _id);
        if (id != 0)
        {
            return new UserId(id);
        }

        var me = await rest.GetCurrentUserAsync(cancellationToken: cancellationToken);
        Volatile.Write(ref _id, me.Id);
        return new UserId(me.Id);
    }
}
