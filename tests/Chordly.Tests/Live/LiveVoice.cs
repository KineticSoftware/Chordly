using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Chordly.Common;
using NetCord;
using NetCord.Gateway;
using WebSocketException = System.Net.WebSockets.WebSocketException;

namespace Chordly.Tests.Live;

/// <summary>
/// A bot's own place in a voice or stage channel. A bot can only join one over the gateway, which no tool does, so the live run joins
/// this way, sends no audio, and then lets the tools act on the bot: the test bot itself, or the member bot from the outside. It also hears the status line of a voice channel,
/// which Discord tells nobody over REST.
/// </summary>
internal sealed class LiveVoice : IAsyncDisposable
{
    /// <summary>What the connection asks for: voice channel statuses come with the first, voice states with the second. Neither is privileged.</summary>
    internal const GatewayIntents Intents = GatewayIntents.Guilds | GatewayIntents.GuildVoiceStates;

    private readonly GatewayClient _client;
    private readonly ulong _guild;
    private readonly ConcurrentDictionary<string, string> _statuses = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _losses = new();

    private LiveVoice(GatewayClient client, ulong guild)
    {
        _client = client;
        _guild = guild;
    }

    /// <summary>When the bot was out of voice or its connection ended, in the order it was told; empty when it never was.</summary>
    public string Losses => string.Join("; ", _losses);

    /// <summary>Opens the connection and waits until Discord says it is ready.</summary>
    /// <param name="gateways">Makes the client.</param>
    /// <param name="token">The bot's token.</param>
    /// <param name="guild">ID of the test server.</param>
    /// <returns>The connection, in no voice channel yet.</returns>
    public static async Task<LiveVoice> ConnectAsync(GatewayFactory gateways, string token, string guild)
    {
        var client = gateways.Create(token, presence: null);
        var voice = new LiveVoice(client, Id(guild));
        client.UnknownEvent += dispatch =>
        {
            voice.Hear(dispatch.Name, dispatch.Data);
            return default;
        };
        client.VoiceStateUpdate += state =>
        {
            if (state.UserId == client.Id && state.ChannelId is null)
            {
                voice.Lose("in no voice channel");
            }

            return default;
        };
        client.Disconnect += end =>
        {
            voice.Lose(string.Create(CultureInfo.InvariantCulture, $"connection ended with code {end.CloseStatus}"));
            return default;
        };
        await OpenAsync(client);
        return voice;
    }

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
            await client.StartAsync(cancellationToken: LiveStop.Token);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30), LiveStop.Token);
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
        => _client.UpdateVoiceStateAsync(new VoiceStateProperties(_guild, Id(channel)) { SelfMute = true, SelfDeaf = false }, cancellationToken: LiveStop.Token);

    /// <summary>Waits a while for Discord to report the status line of a voice channel.</summary>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="status">The status line; empty for none.</param>
    /// <returns>Whether it was reported.</returns>
    public async Task<bool> HearsStatusAsync(string channel, string status)
    {
        for (var tries = 0; tries < 75; tries++)
        {
            if (_statuses.TryGetValue(channel, out var heard) && heard == status)
            {
                return true;
            }

            await Task.Delay(200, LiveStop.Token);
        }

        return false;
    }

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

    private void Lose(string what) => _losses.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.UtcNow:HH:mm:ss} {what}"));

    private void Hear(string name, JsonElement data)
    {
        if (name == "VOICE_CHANNEL_STATUS_UPDATE" && data.GetProperty("id").GetString() is { } channel)
        {
            _statuses[channel] = data.TryGetProperty("status", out var status) ? status.GetString() ?? string.Empty : string.Empty;
        }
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
