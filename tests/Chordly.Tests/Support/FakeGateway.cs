using System.Text;
using System.Threading.Channels;
using Chordly.Common;
using NetCord.Gateway.Compression;
using NetCord.Gateway.WebSockets;
using NetCord.Gateway;
using NetCord.Rest;
using NetCord;

namespace Chordly.Tests.Support;

/// <summary>
/// A stand-in for Discord's gateway. It is the <see cref="GatewayFactory"/> the services are given, and the WebSocket the client it
/// builds talks to: the test pushes the frames Discord would send (hello, ready, interactions) and reads what the client sent back.
/// REST calls the client makes (such as answering an interaction) go to the given fake Discord handler.
/// </summary>
internal sealed class FakeGateway(FakeDiscordHandler discord) : GatewayFactory, IWebSocketConnectionProvider, IDisposable
{
    private readonly object _gate = new();
    private readonly List<string> _sent = [];
    private readonly StringWriter _clientLog = new();
    private Connection? _connection;

    /// <summary>When set, opening the connection fails with this exception (as when Discord cannot be reached).</summary>
    public Exception? OpenFailure { get; set; }

    /// <summary>The client the services built.</summary>
    public GatewayClient? Client { get; private set; }

    /// <summary>The presence the client was asked to start with.</summary>
    public PresenceProperties? Presence { get; private set; }

    /// <summary>What the client itself logged (connection, heartbeat and event handling), to explain a test that waits in vain.</summary>
    public string ClientLog => _clientLog.ToString();

    public int Connections { get; private set; }

    public bool Closed => _connection?.IsClosed ?? false;

    /// <summary>Every message the client sent, as JSON text.</summary>
    public IReadOnlyList<string> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    public override GatewayClient Create(string token, PresenceProperties? presence)
    {
        Presence = presence;
        return Client = new GatewayClient(new BotToken(token), new GatewayClientConfiguration
        {
            Intents = 0,
            Presence = presence,
            WebSocketConnectionProvider = this,
            Compression = new UncompressedGatewayCompression(),
            RestClientConfiguration = new RestClientConfiguration { RequestHandler = discord },
            Logger = new NetCord.Logging.TextWriterLogger(_clientLog, NetCord.Logging.LogLevel.Debug),
        });
    }

    IWebSocketConnection IWebSocketConnectionProvider.CreateConnection()
    {
        Connections++;
        return _connection = new Connection(this);
    }

    public void Dispose() => _connection?.Dispose();

    /// <summary>Sends the client a frame, as Discord would.</summary>
    public void Push(string json) => _connection!.Incoming.Writer.TryWrite(Encoding.UTF8.GetBytes(json));

    /// <summary>The hello that follows a connection, with a heartbeat interval far longer than any test.</summary>
    public void PushHello() => Push("""{"op":10,"d":{"heartbeat_interval":3600000}}""");

    /// <summary>The ready that follows the client's identify, for the bot with this id.</summary>
    public void PushReady(ulong botId = FakeDiscordHandler.BotId)
        => Push("""{"op":0,"s":1,"t":"READY","d":{"v":10,"user":{"id":"BOT","username":"carlbot","discriminator":"0","avatar":null,"bot":true},"guilds":[],"session_id":"abc","resume_gateway_url":"wss://gateway.invalid","application":{"id":"BOT","flags":0}}}""".Replace("BOT", botId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));

    /// <summary>Completes the connection the way Discord does: hello, then (after the client's identify) ready.</summary>
    public async Task ConnectAsync()
    {
        PushHello();
        await WaitForSentAsync(m => m.Contains("\"op\":2", StringComparison.Ordinal));
        PushReady();
    }

    /// <summary>A slash-command interaction from a member of a server, or from a direct message when <paramref name="guildId"/> is null.</summary>
    public void PushSlashCommand(string name, ulong? guildId, string optionsJson, string permissions = "32", ulong interactionId = 800000000000000001, string token = "interaction-token")
    {
        const string User = """{"id":"123456789012345678","username":"alice","discriminator":"0","avatar":null}""";
        var who = guildId is null
            ? "\"user\":" + User
            : """ "guild_id":"GUILD","channel_id":"333333333333333333","member":{"user":USER,"roles":[],"joined_at":"2020-01-01T00:00:00.000000+00:00","deaf":false,"mute":false,"flags":0,"permissions":"PERMS"}"""
                .Replace("GUILD", guildId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("USER", User, StringComparison.Ordinal)
                .Replace("PERMS", permissions, StringComparison.Ordinal);
        Push("""{"op":0,"s":2,"t":"INTERACTION_CREATE","d":{"id":"ID","application_id":"BOT","type":2,"token":"TOKEN","version":1,"entitlements":[],"app_permissions":"0","locale":"en-US","attachment_size_limit":8388608,"channel":{"id":"333333333333333333","type":0},WHO,"data":{"id":"900000000000000009","name":"NAME","type":1,"options":OPTIONS}}}"""
            .Replace("ID", interactionId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("BOT", FakeDiscordHandler.BotId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("TOKEN", token, StringComparison.Ordinal)
            .Replace("WHO", who, StringComparison.Ordinal)
            .Replace("NAME", name, StringComparison.Ordinal)
            .Replace("OPTIONS", optionsJson, StringComparison.Ordinal));
    }

    /// <summary>Waits until the client has sent a message that satisfies <paramref name="match"/>, and returns it.</summary>
    public async Task<string> WaitForSentAsync(Func<string, bool> match, TimeSpan? limit = null)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (started.Elapsed < (limit ?? TimeSpan.FromSeconds(30)))
        {
            if (Sent.FirstOrDefault(match) is { } found)
            {
                return found;
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("The client did not send the message the test waited for. It sent: " + string.Join(" | ", Sent) + Environment.NewLine + _clientLog);
    }

    private sealed class Connection(FakeGateway owner) : IWebSocketConnection
    {
        public System.Threading.Channels.Channel<byte[]> Incoming { get; } = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();

        public bool IsClosed { get; private set; }

        public int? CloseStatus { get; private set; }

        public string? CloseStatusDescription { get; private set; }

        public ValueTask OpenAsync(Uri uri, CancellationToken cancellationToken = default)
            => owner.OpenFailure is { } failure ? ValueTask.FromException(failure) : ValueTask.CompletedTask;

        public async ValueTask<WebSocketConnectionReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                var frame = await Incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                frame.CopyTo(buffer);
                return new WebSocketConnectionReceiveResult(frame.Length, WebSocketMessageType.Text, endOfMessage: true);
            }
            catch (ChannelClosedException)
            {
                return new WebSocketConnectionReceiveResult(0, WebSocketMessageType.Close, endOfMessage: true);
            }
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, WebSocketMessageFlags messageFlags, CancellationToken cancellationToken = default)
        {
            lock (owner._gate)
            {
                owner._sent.Add(Encoding.UTF8.GetString(buffer.Span));
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(int closeStatus, string? closeStatusDescription, CancellationToken cancellationToken = default)
        {
            CloseStatus = closeStatus;
            CloseStatusDescription = closeStatusDescription;
            End();
            return ValueTask.CompletedTask;
        }

        public void Abort() => End();

        public void Dispose() => End();

        private void End()
        {
            IsClosed = true;
            Incoming.Writer.TryComplete();
        }
    }
}
