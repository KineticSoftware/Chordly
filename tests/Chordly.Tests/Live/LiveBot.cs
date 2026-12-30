using Chordly.Configuration;
using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>A REST client for the test bot, for what the live run must do and no tool can.</summary>
internal static class LiveBot
{
    /// <summary>A client for the bot the server processes use.</summary>
    /// <returns>The client; the caller disposes of it.</returns>
    public static RestClient CreateClient()
    {
        // As LiveRun starts the servers: with a token file, a token in the environment is another bot's and is left out.
        var fromFile = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CHORDLY_DISCORD_TOKEN_FILE"));
        var token = SecretFiles.Read(
            "CHORDLY_DISCORD_TOKEN",
            name => fromFile && name == "CHORDLY_DISCORD_TOKEN" ? null : Environment.GetEnvironmentVariable(name));
        Assert.False(string.IsNullOrWhiteSpace(token), "The live test needs the test bot's token.");
        return new RestClient(new BotToken(token));
    }
}
