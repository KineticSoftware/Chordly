using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>A REST client for a bot, for what the live run must do and no tool can.</summary>
internal static class LiveBot
{
    /// <summary>A client for any of the bots. None of its requests waits for a limit that lasts long (see <see cref="LiveLimits"/>).</summary>
    /// <param name="token">The bot's token.</param>
    /// <param name="limits">Sends the requests and remembers Discord's limits, or null when the caller does not ask about them.</param>
    /// <returns>The client; the caller disposes of it.</returns>
    public static RestClient CreateClient(string token, LiveLimits? limits = null)
        => new(new BotToken(token), new RestClientConfiguration { RequestHandler = limits ?? new LiveLimits(new RestRequestHandler()) });
}
