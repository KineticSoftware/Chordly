using ModelContextProtocol;
using NetCord;
using NetCord.Rest;

namespace Chordly.Channels;

/// <summary>The threads <c>list_threads</c> found, without a search.</summary>
/// <param name="Scope">Where they were looked for: a channel or the server.</param>
/// <param name="Threads">The threads.</param>
/// <param name="ChannelNames">Channel names by ID, filled when the whole server was listed.</param>
internal sealed record ThreadListing(string Scope, List<GuildThread> Threads, Dictionary<ulong, string> ChannelNames)
{
    private const int MaxArchived = 100;

    /// <summary>Reads the status argument and checks a channel was given where one is needed.</summary>
    /// <param name="status">active, archived or private; null means active.</param>
    /// <param name="channelId">The channel asked about, or null.</param>
    /// <returns>The status in lower case.</returns>
    public static string ParseStatus(string? status, ChannelId? channelId)
    {
        var which = (status ?? "active").Trim().ToLowerInvariant();
        if (which is not ("active" or "archived" or "private"))
        {
            throw new McpException("status must be active, archived or private.");
        }

        if (which != "active" && channelId is null)
        {
            throw new McpException($"channelId is required to list {which} threads.");
        }

        return which;
    }

    /// <summary>Lists the active threads of the server or a channel, or the archived threads of a channel.</summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="guildId">ID of the server.</param>
    /// <param name="channelId">Only this channel's threads, or null for the whole server.</param>
    /// <param name="status">A status from <see cref="ParseStatus"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What was found.</returns>
    public static async Task<ThreadListing> ReadAsync(RestClient rest, GuildId guildId, ChannelId? channelId, string status, CancellationToken cancellationToken)
    {
        IGuildChannel? parent = null;
        if (channelId is { } id)
        {
            parent = await ChannelDescriptions.GetInGuildAsync(rest, guildId, id, cancellationToken);
            if (parent is not (TextGuildChannel or ForumGuildChannel) || parent is IVoiceGuildChannel or GuildThread)
            {
                throw new McpException($"Channel {id} cannot contain threads.");
            }
        }

        List<GuildThread> found;
        if (status == "active")
        {
            var active = await rest.GetActiveGuildThreadsAsync(guildId.Value, cancellationToken: cancellationToken);
            found = [.. active.Where(t => channelId is null || t.ParentId == channelId.Value.Value)];
        }
        else
        {
            var channel = channelId ?? throw new McpException($"channelId is required to list {status} threads.");
            IAsyncEnumerable<GuildThread> source = status switch
            {
                "archived" => rest.GetPublicArchivedGuildThreadsAsync(channel.Value),
                _ => rest.GetPrivateArchivedGuildThreadsAsync(channel.Value),
            };
            found = await source.Take(MaxArchived).ToListAsync(cancellationToken);
        }

        Dictionary<ulong, string> names = [];
        if (channelId is null && found.Count > 0)
        {
            foreach (var channel in await rest.GetGuildChannelsAsync(guildId.Value, cancellationToken: cancellationToken))
            {
                names[channel.Id] = channel.Name;
            }
        }

        return new ThreadListing(parent is null ? "the server" : $"#{parent.Name}", found, names);
    }
}
