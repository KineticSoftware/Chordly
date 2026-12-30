using System.Runtime.CompilerServices;
using System.Text.Json;
using NetCord.Rest;
using NetCord.Rest.RateLimits;

namespace Chordly.Common;

/// <summary><see cref="IDiscordReads"/> through NetCord's REST client, so its rate limits, errors and the access guard apply.</summary>
/// <param name="rest">The Discord REST client.</param>
internal sealed class NetCordReads(RestClient rest) : IDiscordReads
{
    /// <inheritdoc />
    /// <remarks>The same request NetCord makes for the server, query and rate-limit resource included.</remarks>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<PooledJson> ServerAsync(GuildId guild, CancellationToken cancellationToken)
        => await RawRest.GetPooledAsync(rest, $"/guilds/{guild}", cancellationToken, "?with_counts=True", new TopLevelResourceInfo(guild.Value))
            ?? throw new JsonException("Discord sent an empty answer instead of the server.");

    /// <inheritdoc />
    public ValueTask<PooledJson> ChannelsAsync(GuildId guild, CancellationToken cancellationToken)
        => new(RawRest.GetGuildListAsync(rest, $"/guilds/{guild}/channels", guild, cancellationToken));

    /// <inheritdoc />
    public ValueTask<PooledJson> RolesAsync(GuildId guild, CancellationToken cancellationToken)
        => new(RawRest.GetGuildListAsync(rest, $"/guilds/{guild}/roles", guild, cancellationToken));

    /// <inheritdoc />
    public ValueTask<PooledJson> MembersAsync(GuildId guild, int limit, UserId? after, CancellationToken cancellationToken)
        => new(RawRest.GetGuildListAsync(
            rest, $"/guilds/{guild}/members", guild, cancellationToken, after is { } id ? $"?limit={limit}&after={id}" : $"?limit={limit}"));

    /// <inheritdoc />
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<string> UsernameAsync(UserId user, CancellationToken cancellationToken)
        => (await rest.GetUserAsync(user.Value, cancellationToken: cancellationToken)).Username;
}
