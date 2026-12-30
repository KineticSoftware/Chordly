using System.Globalization;
using Chordly.Common;
using NetCord;
using NetCord.Gateway;
using WebSocketException = System.Net.WebSockets.WebSocketException;

namespace Chordly.Tests.Live;

/// <summary>
/// The member bot's own place in a voice or stage channel. A bot can only join one over the gateway, so the run joins this way and
/// sends no audio, and the tools then act on it from the outside.
/// </summary>
internal sealed class LiveMemberVoice : IAsyncDisposable
{
    /// <summary>What the connection asks for. Neither is a privileged intent, which the member bot does not have.</summary>
    internal const GatewayIntents Intents = GatewayIntents.Guilds | GatewayIntents.GuildVoiceStates;

    private readonly GatewayClient _client;
    private readonly ulong _guild;

    private LiveMemberVoice(GatewayClient client, ulong guild)
    {
        _client = client;
        _guild = guild;
    }

    /// <summary>Opens the connection and waits until Discord says it is ready.</summary>
    /// <param name="gateways">Makes the client.</param>
    /// <param name="token">The bot's token.</param>
    /// <param name="guild">ID of the test server.</param>
    /// <returns>The connection, in no voice channel yet.</returns>
    public static async Task<LiveMemberVoice> ConnectAsync(GatewayFactory gateways, string token, string guild)
        => new(await OpenAsync(gateways.Create(token, presence: null)), Id(guild));

    /// <summary>Starts a gateway client and waits until Discord says it is ready. One that does not get there is closed.</summary>
    /// <param name="client">The client.</param>
    /// <returns>The same client, connected.</returns>
    internal static async Task<GatewayClient> OpenAsync(GatewayClient client)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Ready += _ =>
        {
            ready.TrySetResult();
            return default;
        };
        client.Disconnect += end =>
        {
            // Such as for an intent the bot does not have. Discord would not answer another try either.
            if (!end.Reconnect)
            {
                ready.TrySetException(new WebSocketException($"Discord closed the connection with code {end.CloseStatus}."));
            }

            return default;
        };
        try
        {
            await client.StartAsync(cancellationToken: TestContext.Current.CancellationToken);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            return client;
        }
        catch
        {
            await GatewayFactory.CloseAsync(client, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Joins a voice or stage channel. Discord answers later, so the caller looks for the voice state.</summary>
    /// <param name="channel">ID of the channel.</param>
    public ValueTask JoinAsync(string channel)
        => _client.UpdateVoiceStateAsync(new VoiceStateProperties(_guild, Id(channel)) { SelfMute = true, SelfDeaf = false }, cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>Leaves whatever voice channel the bot is in and closes the connection, also when the run was cancelled.</summary>
    public async ValueTask DisposeAsync()
    {
        // While a lost connection is being made anew this would wait for as long as that takes.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await _client.UpdateVoiceStateAsync(new VoiceStateProperties(_guild, null), cancellationToken: limit.Token);
        }
        catch (Exception e) when (e is InvalidOperationException or OperationCanceledException or WebSocketException)
        {
            // The connection is gone, and Discord takes the bot out of voice with it.
        }

        await GatewayFactory.CloseAsync(_client, limit.Token);
    }

    private static ulong Id(string id) => ulong.Parse(id, CultureInfo.InvariantCulture);

    /// <summary>Makes a connection with the given intents; Chordly's own asks for none.</summary>
    /// <param name="intents">What the connection asks for.</param>
    internal sealed class Gateways(GatewayIntents intents) : GatewayFactory
    {
        /// <inheritdoc />
        public override GatewayClient Create(string token, PresenceProperties? presence)
            => new(new BotToken(token), new GatewayClientConfiguration { Intents = intents, Presence = presence });
    }
}
