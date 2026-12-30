using System.Collections.Concurrent;
using Chordly.Hosting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Chordly.Tests.Live;

/// <summary>The profile a server process gives the bot when it starts.</summary>
/// <param name="Nickname">The nickname.</param>
/// <param name="Bio">The bio.</param>
/// <param name="AvatarPath">The picture file for the avatar, or null for none.</param>
/// <param name="BannerPath">The picture file for the banner, or null for none.</param>
internal sealed record LiveProfile(string Nickname, string Bio, string? AvatarPath = null, string? BannerPath = null);

/// <summary>
/// A server process of its own that applies a profile to the bot when it starts, which the processes of <see cref="LiveRun"/> are
/// told not to do. It is over with the change before it answers, so once it is connected the change can be looked for.
/// </summary>
internal sealed class LiveIdentity : IAsyncDisposable
{
    private readonly McpClient _client;
    private readonly ConcurrentQueue<string> _said;

    private LiveIdentity(McpClient client, ConcurrentQueue<string> said)
    {
        _client = client;
        _said = said;
    }

    /// <summary>What the process wrote about the profile, or a note that it wrote nothing.</summary>
    public string Said => _said.LastOrDefault() ?? "The process said nothing about the profile.";

    /// <summary>Starts a process and waits until it can be called.</summary>
    /// <param name="guildId">The only server it may act in.</param>
    /// <param name="dataDirectory">Where it keeps the names it is to remember.</param>
    /// <param name="profile">The profile it applies.</param>
    /// <returns>The process.</returns>
    public static async Task<LiveIdentity> StartAsync(string guildId, string dataDirectory, LiveProfile profile)
    {
        ConcurrentQueue<string> said = new();
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "chordly-identity",
            Command = "dotnet",
            Arguments = [typeof(ServiceCollectionExtensions).Assembly.Location],
            EnvironmentVariables = EnvironmentFor(guildId, dataDirectory, Environment.GetEnvironmentVariable("CHORDLY_DISCORD_TOKEN_FILE"), profile),
            StandardErrorLines = line =>
            {
                if (line.Contains("bot identity", StringComparison.Ordinal))
                {
                    said.Enqueue(line);
                }
            },
        });
        return new LiveIdentity(await McpClient.CreateAsync(transport, cancellationToken: TestContext.Current.CancellationToken), said);
    }

    /// <summary>Changes the bot's nickname and bio through this process, which then remembers them.</summary>
    /// <param name="nickname">The nickname.</param>
    /// <param name="bio">The bio.</param>
    /// <returns>Whether the call ended in an error, and its answer.</returns>
    public async Task<(bool IsError, string Text)> RenameAsync(string nickname, string bio)
    {
        var result = await _client.CallToolAsync(
            "edit_bot_identity", new Dictionary<string, object?> { ["nickname"] = nickname, ["bio"] = bio }, cancellationToken: TestContext.Current.CancellationToken);
        return (result.IsError == true, string.Join('\n', result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();

    /// <summary>What the process is started with: as the run's own, and the profile.</summary>
    /// <param name="guildId">The only server it may act in.</param>
    /// <param name="dataDirectory">Where it keeps the names it is to remember.</param>
    /// <param name="tokenFile">The developer's CHORDLY_DISCORD_TOKEN_FILE, if set.</param>
    /// <param name="profile">The profile it applies.</param>
    /// <returns>The variables; one with no value is taken away from the process.</returns>
    internal static Dictionary<string, string?> EnvironmentFor(string guildId, string dataDirectory, string? tokenFile, LiveProfile profile)
    {
        var environment = LiveRun.EnvironmentFor(guildId, dataDirectory, preview: false, tokenFile);
        environment["CHORDLY_BOT_APPLY_IDENTITY"] = "true";
        environment["CHORDLY_BOT_NICKNAME"] = profile.Nickname;
        environment["CHORDLY_BOT_BIO"] = profile.Bio;
        environment["CHORDLY_BOT_AVATAR_PATH"] = profile.AvatarPath;
        environment["CHORDLY_BOT_BANNER_PATH"] = profile.BannerPath;
        return environment;
    }
}
