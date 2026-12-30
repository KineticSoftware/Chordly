using Chordly.Configuration;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// The test bot's own Server Members intent, which the live run switches off to see what the tools say without it, and back on.
/// Discord lets a bot in fewer than 100 servers change its limited intent flags through the API.
/// </summary>
internal sealed class LiveIntent : IDisposable
{
    private const ApplicationFlags Members = ApplicationFlags.GatewayGuildUsersLimited;

    /// <summary>The only flags Discord accepts in an edit; the others it keeps as they are.</summary>
    private const ApplicationFlags Editable = ApplicationFlags.GatewayPresenceLimited | Members | ApplicationFlags.GatewayMessageContentLimited;

    private readonly RestClient _rest;

    private LiveIntent(RestClient rest) => _rest = rest;

    /// <summary>A client for the bot the server processes use.</summary>
    /// <returns>The client.</returns>
    public static LiveIntent ForTestBot()
    {
        // As LiveRun starts the servers: with a token file, a token in the environment is another bot's and is left out.
        var fromFile = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHORDLY_DISCORD_TOKEN_FILE"));
        var token = SecretFiles.Read(
            "CHORDLY_DISCORD_TOKEN",
            name => fromFile && name == "CHORDLY_DISCORD_TOKEN" ? null : Environment.GetEnvironmentVariable(name));
        Assert.False(string.IsNullOrWhiteSpace(token), "The live test needs the test bot's token.");
        return new LiveIntent(new RestClient(new BotToken(token)));
    }

    /// <summary>The bot's username, which a member search can look for.</summary>
    /// <returns>The name.</returns>
    public async Task<string> BotNameAsync()
        => (await _rest.GetCurrentUserAsync(cancellationToken: TestContext.Current.CancellationToken)).Username;

    /// <summary>The flags to send so that the Server Members intent is on or off and the other intents stay as they are.</summary>
    /// <param name="current">The application's flags now.</param>
    /// <param name="on">Whether the intent is wanted.</param>
    /// <returns>The editable flags.</returns>
    internal static ApplicationFlags With(ApplicationFlags current, bool on)
        => (current & Editable & ~Members) | (on ? Members : 0);

    /// <summary>
    /// Switches the intent on or off, unless it already is. It does not stop when the run is cancelled, so that a run that is
    /// giving up still puts the intent back.
    /// </summary>
    /// <param name="on">Whether the intent is wanted.</param>
    public async Task SetAsync(bool on)
    {
        var flags = (await _rest.GetCurrentApplicationAsync(cancellationToken: CancellationToken.None)).Flags ?? 0;
        if (flags.HasFlag(Members) != on)
        {
            await _rest.ModifyCurrentApplicationAsync(options => options.Flags = With(flags, on), cancellationToken: CancellationToken.None);
        }
    }

    public void Dispose() => _rest.Dispose();
}
