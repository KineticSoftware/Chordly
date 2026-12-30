using System.Net;
using System.Text.Json;
using Chordly.Common;
using Chordly.Tests.Support;
using NetCord.Rest;
using static Chordly.Tests.Support.McpTestHelpers;

namespace Chordly.Tests.Common;

/// <summary>The reads behind <see cref="IDiscordReads"/>: what is asked of Discord, and that nothing of the library shows.</summary>
public class NetCordReadsTests
{
    [Fact]
    public async Task Each_read_asks_Discord_for_its_own_thing()
    {
        var discord = new FakeDiscordHandler()
            .On(HttpMethod.Get, $"/guilds/{GuildId}", "{}")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/channels", "[]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/roles", "[]")
            .On(HttpMethod.Get, $"/guilds/{GuildId}/members", "[]")
            .On(HttpMethod.Get, "/users/5", """{"id":"5","username":"owner","discriminator":"0","avatar":null}""");
        var reads = new NetCordReads(discord.CreateClient());
        var cancellation = TestContext.Current.CancellationToken;

        using (await reads.ServerAsync(new(GuildId), cancellation))
        using (await reads.ChannelsAsync(new(GuildId), cancellation))
        using (await reads.RolesAsync(new(GuildId), cancellation))
        using (await reads.MembersAsync(new(GuildId), 7, after: null, cancellation))
        using (await reads.MembersAsync(new(GuildId), 1000, new(9), cancellation))
        {
            Assert.Equal("owner", await reads.UsernameAsync(new(5), cancellation));
        }

        Assert.Equal(
            [
                $"/guilds/{GuildId}?with_counts=True", $"/guilds/{GuildId}/channels", $"/guilds/{GuildId}/roles",
                $"/guilds/{GuildId}/members?limit=7", $"/guilds/{GuildId}/members?limit=1000&after=9", "/users/5",
            ],
            discord.Requests.Select(r => r.PathAndQuery));
    }

    [Fact]
    public async Task A_server_answer_without_a_body_is_an_error()
    {
        var discord = new FakeDiscordHandler { Override = _ => new(HttpStatusCode.NoContent) };

        await Assert.ThrowsAsync<JsonException>(
            async () => await new NetCordReads(discord.CreateClient()).ServerAsync(new(GuildId), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_rate_limit_that_NetCord_ran_into_holds_the_username_back_too()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var discord = new FakeDiscordHandler
        {
            Override = _ =>
            {
                var answer = FakeDiscordHandler.LimitUsedUp();
                answer.Content = new StringContent("""{"id":"5","username":"owner","discriminator":"0","avatar":null}""");
                return answer;
            },
        };
        using var rest = discord.CreateClient();
        await rest.GetUserAsync(5, cancellationToken: cancel.Token);

        var username = new NetCordReads(rest).UsernameAsync(new(5), cancel.Token).AsTask();

        // The fake answers at once and the limit lasts an hour, so a read that is not held back has already finished.
        Assert.False(username.IsCompleted);
        Assert.Single(discord.Requests);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => username.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_interface_shows_nothing_of_the_Discord_library()
    {
        var shown = typeof(IDiscordReads).GetMethods()
            .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType))
            .SelectMany(Flatten);

        Assert.DoesNotContain(shown, t => t.Assembly == typeof(RestClient).Assembly);

        static IEnumerable<Type> Flatten(Type type) => type.GetGenericArguments().SelectMany(Flatten).Append(type);
    }
}
