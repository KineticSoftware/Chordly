using System.Collections.Concurrent;
using System.Globalization;
using Chordly.Common;
using NetCord;
using NetCord.Gateway;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// Hears how other bots are shown: online or not, and their custom status. Discord tells that over the gateway only, and only a bot
/// with the Presence intent, so the test bot listens and the run switches that intent on for it first.
/// </summary>
internal sealed class LivePresence : IAsyncDisposable
{
    /// <summary>What the connection asks for; the second is the privileged one.</summary>
    internal const GatewayIntents Intents = GatewayIntents.Guilds | GatewayIntents.GuildPresences;

    private const ApplicationFlags Presences = ApplicationFlags.GatewayPresenceLimited;

    /// <summary>The only flags Discord accepts in an edit; the others it keeps as they are.</summary>
    private const ApplicationFlags Editable = Presences | ApplicationFlags.GatewayGuildUsersLimited | ApplicationFlags.GatewayMessageContentLimited;

    private readonly GatewayClient _client;
    private readonly ConcurrentDictionary<ulong, (UserStatusType Status, string? Text)> _shown;

    private LivePresence(GatewayClient client, ConcurrentDictionary<ulong, (UserStatusType Status, string? Text)> shown)
    {
        _client = client;
        _shown = shown;
    }

    /// <summary>Starts to listen.</summary>
    /// <param name="gateways">Makes the client.</param>
    /// <param name="token">Token of a bot whose Presence intent is on.</param>
    /// <returns>The connection.</returns>
    public static async Task<LivePresence> ConnectAsync(GatewayFactory gateways, string token)
    {
        var shown = new ConcurrentDictionary<ulong, (UserStatusType Status, string? Text)>();
        var client = gateways.Create(token, presence: null);
        client.PresenceUpdate += presence =>
        {
            shown[presence.User.Id] = (presence.Status, presence.Activities?.FirstOrDefault(activity => activity.Type == UserActivityType.Custom)?.State);
            return default;
        };
        return new LivePresence(await LiveMemberVoice.OpenAsync(client), shown);
    }

    /// <summary>Waits a while until a user is shown in some way.</summary>
    /// <param name="user">ID of the user.</param>
    /// <param name="status">The status.</param>
    /// <param name="text">The custom status, or null for any.</param>
    /// <param name="limit">How long to wait.</param>
    /// <returns>Whether it was heard.</returns>
    public async Task<bool> HearsAsync(string user, UserStatusType status, string? text, TimeSpan limit)
    {
        var id = ulong.Parse(user, CultureInfo.InvariantCulture);
        for (var waited = TimeSpan.Zero; waited < limit; waited += TimeSpan.FromMilliseconds(200))
        {
            if (_shown.TryGetValue(id, out var heard) && heard.Status == status && (text is null || heard.Text == text))
            {
                return true;
            }

            await Task.Delay(200, TestContext.Current.CancellationToken);
        }

        return false;
    }

    /// <summary>The flags to send so that the Presence intent is on or off and the other intents stay as they are.</summary>
    /// <param name="current">The application's flags now.</param>
    /// <param name="on">Whether the intent is wanted.</param>
    /// <returns>The editable flags.</returns>
    internal static ApplicationFlags With(ApplicationFlags current, bool on)
        => (current & Editable & ~Presences) | (on ? Presences : 0);

    /// <summary>Switches a bot's own Presence intent on or off. It does not stop when the run is cancelled, so it can be put back.</summary>
    /// <param name="rest">A client for the bot.</param>
    /// <param name="on">Whether the intent is wanted.</param>
    /// <returns>Whether it was on before.</returns>
    public static async Task<bool> SwitchAsync(RestClient rest, bool on)
    {
        var flags = (await rest.GetCurrentApplicationAsync(cancellationToken: CancellationToken.None)).Flags ?? 0;
        var was = flags.HasFlag(Presences);
        if (was != on)
        {
            await rest.ModifyCurrentApplicationAsync(options => options.Flags = With(flags, on), cancellationToken: CancellationToken.None);
        }

        return was;
    }

    /// <summary>Closes the connection.</summary>
    public async ValueTask DisposeAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await GatewayFactory.CloseAsync(_client, limit.Token);
    }
}
