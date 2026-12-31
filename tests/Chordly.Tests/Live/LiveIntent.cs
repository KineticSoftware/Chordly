using Chordly.Configuration;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The test bot's own Server Members and Message Content intents, which the live run switches off, one at a time, to see what the
/// tools say without them, and back on. Discord lets a bot in fewer than 100 servers change its limited intent flags through the API.
/// </summary>
internal sealed class LiveIntent : IDisposable
{
    private const ApplicationFlags Members = ApplicationFlags.GatewayGuildUsersLimited;

    private const ApplicationFlags Content = ApplicationFlags.GatewayMessageContentLimited;

    /// <summary>The only flags Discord accepts in an edit; the others it keeps as they are.</summary>
    private const ApplicationFlags Editable = ApplicationFlags.GatewayPresenceLimited | Members | Content;

    private readonly RestClient _rest;

    private LiveIntent(RestClient rest) => _rest = rest;

    /// <summary>A client for the bot of a run.</summary>
    /// <param name="bot">The bot, whose own intents are switched.</param>
    /// <returns>The client.</returns>
    public static LiveIntent For(LiveTestBot bot) => new(bot.CreateClient());

    /// <summary>The bot's username, which a member search can look for.</summary>
    /// <returns>The name.</returns>
    public async Task<string> BotNameAsync()
        => (await _rest.GetCurrentUserAsync(cancellationToken: LiveStop.Token)).Username;

    /// <summary>The flags to send so that the Server Members intent is on or off and the other intents stay as they are.</summary>
    /// <param name="current">The application's flags now.</param>
    /// <param name="on">Whether the intent is wanted.</param>
    /// <returns>The editable flags.</returns>
    internal static ApplicationFlags With(ApplicationFlags current, bool on) => With(current, Members, on);

    /// <summary>As the other <c>With</c>, for the Message Content intent.</summary>
    /// <param name="current">The application's flags now.</param>
    /// <param name="on">Whether the intent is wanted.</param>
    /// <returns>The editable flags.</returns>
    internal static ApplicationFlags WithContent(ApplicationFlags current, bool on) => With(current, Content, on);

    private static ApplicationFlags With(ApplicationFlags current, ApplicationFlags intent, bool on)
        => (current & Editable & ~intent) | (on ? intent : 0);

    /// <summary>
    /// Switches the Server Members intent on or off, unless it already is. It does not stop when the run is cancelled, so that a run
    /// that is giving up still puts the intent back.
    /// </summary>
    /// <param name="on">Whether the intent is wanted.</param>
    public Task SetAsync(bool on) => SetAsync(Members, on);

    /// <summary>As <see cref="SetAsync(bool)"/>, for the Message Content intent.</summary>
    /// <param name="on">Whether the intent is wanted.</param>
    public Task SetContentAsync(bool on) => SetAsync(Content, on);

    private async Task SetAsync(ApplicationFlags intent, bool on)
    {
        var flags = (await _rest.GetCurrentApplicationAsync(cancellationToken: CancellationToken.None)).Flags ?? 0;
        if (flags.HasFlag(intent) != on)
        {
            await _rest.ModifyCurrentApplicationAsync(options => options.Flags = With(flags, intent, on), cancellationToken: CancellationToken.None);
        }
    }

    public void Dispose() => _rest.Dispose();
}
