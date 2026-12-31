using Chordly.Configuration;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>A REST client for the test bot, for what the live run must do and no tool can.</summary>
internal static class LiveBot
{
    /// <summary>A client for the bot the server processes use.</summary>
    /// <param name="limits">Sends the requests and remembers Discord's limits, or null when the caller does not ask about them.</param>
    /// <returns>The client; the caller disposes of it.</returns>
    public static RestClient CreateClient(LiveLimits? limits = null)
        => CreateClient(Token(Environment.GetEnvironmentVariable), limits);

    /// <summary>A client for any of the bots. None of its requests waits for a limit that lasts long (see <see cref="LiveLimits"/>).</summary>
    /// <param name="token">The bot's token.</param>
    /// <param name="limits">Sends the requests and remembers Discord's limits, or null when the caller does not ask about them.</param>
    /// <returns>The client; the caller disposes of it.</returns>
    public static RestClient CreateClient(string token, LiveLimits? limits = null)
        => new(new BotToken(token), new RestClientConfiguration { RequestHandler = limits ?? new LiveLimits(new RestRequestHandler()) });

    /// <summary>The test bot's token, from the token file when one is set.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="readFile">Reads a file's text, or null for the file system.</param>
    /// <returns>The token.</returns>
    internal static string Token(Func<string, string?> environment, Func<string, string>? readFile = null)
    {
        // As LiveRun starts the servers: with a token file, a token in the environment is another bot's and is left out.
        var fromFile = !string.IsNullOrWhiteSpace(environment("CHORDLY_DISCORD_TOKEN_FILE"));
        var token = SecretFiles.Read("CHORDLY_DISCORD_TOKEN", name => fromFile && name == "CHORDLY_DISCORD_TOKEN" ? null : environment(name), readFile);
        Assert.False(string.IsNullOrWhiteSpace(token), "The live test needs the test bot's token.");
        return token;
    }
}
