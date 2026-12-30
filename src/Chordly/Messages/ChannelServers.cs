using System.Collections.Concurrent;
using NetCord;
using NetCord.JsonModels;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>
/// Which server a channel is in, for the link to a message. Discord is asked once and the answer is remembered: a channel never
/// moves to another server, and a direct message never becomes part of one.
/// </summary>
/// <remarks>
/// Apart from what the access guard remembers: that one decides what may be sent and exists only while access is limited.
/// </remarks>
public sealed class ChannelServers(RestClient rest)
{
    private readonly ConcurrentDictionary<ChannelId, GuildId?> _servers = new();

    /// <summary>How many channels are remembered before the memory is cleared.</summary>
    internal int MaxRemembered { get; init; } = 10_000;

    /// <summary>The server a channel is in. A look-up that fails is not remembered, so the next call asks again.</summary>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The server, or null for a direct message.</returns>
    /// <exception cref="RestException">Discord did not say.</exception>
    public ValueTask<GuildId?> FindAsync(ChannelId channel, CancellationToken cancellationToken)
        => _servers.TryGetValue(channel, out var server) ? new(server) : new(LookUpAsync(channel, cancellationToken));

    /// <summary>Asks Discord for a channel's server and remembers it.</summary>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The server, or null for a direct message.</returns>
    private async Task<GuildId?> LookUpAsync(ChannelId channel, CancellationToken cancellationToken)
    {
        var found = await rest.GetChannelAsync(channel.Value, cancellationToken: cancellationToken);
        // From Discord's own JSON: a type NetCord does not know arrives as a plain channel, which looks like a direct message.
        GuildId? server = ((IJsonModel<JsonChannel>)found).JsonModel.GuildId is { } id ? new GuildId(id) : null;
        if (_servers.Count >= MaxRemembered)
        {
            _servers.Clear();
        }

        _servers[channel] = server;
        return server;
    }
}
