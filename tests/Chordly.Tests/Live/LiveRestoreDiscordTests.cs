using System.Net;
using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>The restore's requests: bounded in time, and told about without names.</summary>
public class LiveRestoreDiscordTests
{
    /// <summary>A rate limit that asks for an hour does not hang the restore.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_request_does_not_wait_forever()
    {
        var handler = new FakeDiscordHandler { Override = _ => FakeDiscordHandler.LimitUsedUp() };
        using var rest = handler.CreateClient();
        using var http = new HttpClient();
        var discord = new LiveRestoreDiscord(rest, http, TimeSpan.FromMilliseconds(200));
        await discord.GetAsync($"/users/@me/guilds");

        var waited = await Record.ExceptionAsync(() => discord.GetAsync($"/users/@me/guilds"));

        Assert.Equal("no answer in time", LiveRestoreDiscord.Describe(Assert.IsType<OperationCanceledException>(waited, exactMatch: false)));
    }

    /// <summary>What is not there is null, and another refusal is an error that says only numbers.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_refusal_is_told_by_its_numbers()
    {
        var handler = new FakeDiscordHandler().On(HttpMethod.Get, "/users/1", FakeDiscordHandler.Error(50001, "Secret name"), HttpStatusCode.Forbidden);
        using var rest = handler.CreateClient();
        using var http = new HttpClient();
        var discord = new LiveRestoreDiscord(rest, http, TimeSpan.FromSeconds(30));

        Assert.Null(await discord.FindAsync($"/users/2"));
        var refused = await Record.ExceptionAsync(() => discord.FindAsync($"/users/1"));
        Assert.Equal("HTTP 403, Discord error 50001", LiveRestoreDiscord.Describe(refused!));
        Assert.Equal("InvalidOperationException", LiveRestoreDiscord.Describe(new InvalidOperationException("Secret name")));
        Assert.Equal("Safe words", LiveRestoreDiscord.Describe(new LiveRestoreException("Safe words")));
    }

    /// <summary>A list that is not a list is an error.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_wrong_shape_is_an_error()
    {
        var handler = new FakeDiscordHandler().On(HttpMethod.Get, "/users/1", "{}").On(HttpMethod.Get, "/users/2", "[]");
        using var rest = handler.CreateClient();
        using var http = new HttpClient();
        var discord = new LiveRestoreDiscord(rest, http, TimeSpan.FromSeconds(30));

        await Assert.ThrowsAsync<LiveRestoreException>(() => discord.ListAsync($"/users/1"));
        await Assert.ThrowsAsync<LiveRestoreException>(() => discord.ObjectAsync($"/users/2"));
    }
}
