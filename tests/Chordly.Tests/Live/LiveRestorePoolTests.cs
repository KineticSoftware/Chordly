using System.Net;
using System.Text.Json.Nodes;

namespace Chordly.Tests.Live;

/// <summary>The restore with more than one test bot, as a stopped run can have used any of them.</summary>
public class LiveRestorePoolTests
{
    private const ulong Second = 444444444444444444, Third = 555555555555555555;

    private static readonly string s_server = $"/guilds/{LiveRestoreFake.Guild}";

    private static readonly (string, string?)[] s_tokens =
        [("CHORDLY_LIVE_BOT_TOKEN_2", LiveRestoreFake.TokenOf(Second)), ("CHORDLY_LIVE_BOT_TOKEN_4", LiveRestoreFake.TokenOf(Third))];

    /// <summary>What belongs to a bot is put back by that bot, whichever it is.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Each_bot_is_put_back_as_itself()
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        var third = fake.AddBot(Third);
        third.Application["flags"] = 1 << 13;
        fake.Members[Third]["nick"] = "chordly-live-kept";
        fake.Members[Third]["avatar"] = "a";
        fake.Lists[$"/applications/{Third}/emojis"].Add((JsonNode)new JsonObject { ["id"] = "61", ["name"] = "chordly_live" });
        fake.Lists[$"/applications/{Third}/commands"].Add((JsonNode)new JsonObject { ["id"] = "62", ["name"] = "botname" });

        var result = await fake.RunAsync(s_tokens);

        Assert.Empty(result.Left);
        Assert.Empty(fake.Writes);
        Assert.Empty(second.Writes);
        Assert.Contains("test bot 4's nickname", result.Changed);
        Assert.Contains("test bot 4's Server Members, Message Content or Presence intent", result.Changed);
        Assert.Null(fake.Members[Third]["nick"]);
        Assert.Null(fake.Members[Third]["avatar"]);
        Assert.Equal((1 << 15) | (1 << 19), (int?)third.Application["flags"]);
        Assert.Empty(fake.Lists[$"/applications/{Third}/emojis"]);
        Assert.Empty(fake.Lists[$"/applications/{Third}/commands"]);
    }

    /// <summary>The server is put back once, by the first bot, and no role is made, as each would count against a bot's limit.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_server_is_put_back_once_and_no_role_is_made()
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        var third = fake.AddBot(Third);
        fake.Server["name"] = "Test server chordly-live";
        fake.Lists[s_server + "/roles"].Add((JsonNode)new JsonObject { ["id"] = "5", ["name"] = "chordly-live-limits" });

        var result = await fake.RunAsync(s_tokens);

        Assert.Empty(result.Left);
        Assert.Equal([$"DELETE {s_server}/roles/5", $"PATCH {s_server}"], fake.Writes.Order(StringComparer.Ordinal));
        Assert.Empty(second.Writes);
        Assert.Empty(third.Writes);
    }

    /// <summary>The nickname variable is about the first bot. Another's own nickname stays.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_nickname_variable_is_the_first_bots()
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Members[Second]["nick"] = "Second";

        await fake.RunAsync([.. s_tokens[..1], ("BOT_NICKNAME", "First")]);

        Assert.Equal("First", (string?)fake.Members[LiveRestoreFake.Bot]["nick"]);
        Assert.Empty(second.Writes);
    }

    /// <summary>A channel that a stopped run hid from everybody but its own bot is found and deleted by that bot, and categories still go last.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_channel_only_one_bot_sees_is_removed_by_it()
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Lists[s_server + "/channels"].Add((JsonNode)LiveRestoreFake.Channel("11", "chordly-live-category", 4));
        fake.Lists[s_server + "/channels"].Add((JsonNode)LiveRestoreFake.Channel("12", "chordly-live-hidden"));
        fake.SeenByOne["12"] = Second;

        var result = await fake.RunAsync(s_tokens[..1]);

        Assert.Empty(result.Left);
        Assert.Equal(["DELETE /channels/11"], fake.Writes);
        Assert.Equal(["DELETE /channels/12"], second.Writes);
    }

    /// <summary>A permission a stopped run left any test bot in the rules channel is taken away.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_left_permission_of_any_bot_is_taken_away()
    {
        LiveRestoreFake fake = new();
        fake.AddBot(Second);
        var overwrites = fake.Lists[s_server + "/channels"][1]!["permission_overwrites"]!.AsArray();
        foreach (var id in (ulong[])[Second, LiveRestoreFake.Member])
        {
            overwrites.Add((JsonNode)new JsonObject { ["id"] = LiveRestoreFake.Text(id), ["allow"] = "2048", ["deny"] = "0" });
        }

        await fake.RunAsync(s_tokens[..1]);

        Assert.Equal([$"DELETE /channels/{LiveRestoreFake.Rules}/permissions/{Second}"], fake.Writes);
    }

    /// <summary>
    /// A bot that is in another server does nothing and fails the restore, by its number, so that a wrong secret is noticed. The
    /// others still put the server back, also when it is the first that is wrong.
    /// </summary>
    /// <param name="isTheFirst">Whether it is the first bot.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bot_in_another_server_is_left_alone_and_told(bool isTheFirst)
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Server["name"] = "Test server chordly-live";
        (isTheFirst ? fake.Servers : second.Servers).Add((JsonNode)new JsonObject { ["id"] = "666666666666666666", ["name"] = "A real server" });

        var result = await fake.RunAsync(s_tokens[..1]);

        Assert.Equal("Test server", (string?)fake.Server["name"]);
        Assert.Empty(isTheFirst ? fake.Writes : second.Writes);
        Assert.StartsWith($"Test bot {(isTheFirst ? 1 : 2)} cannot be used: ", Assert.Single(result.Left), StringComparison.Ordinal);
        Assert.DoesNotContain("A real server", result.Report(), StringComparison.Ordinal);
        Assert.DoesNotContain("666666666666666666", result.Report(), StringComparison.Ordinal);
    }

    /// <summary>When no bot is in the test server alone, nothing is changed.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Without_a_bot_that_may_be_used_nothing_is_changed()
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Servers.Clear();
        second.Servers.Clear();

        var refused = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync(s_tokens[..1]));

        Assert.StartsWith("Nothing was changed.", refused.Message, StringComparison.Ordinal);
        Assert.Empty(fake.Writes);
        Assert.Empty(second.Writes);
    }

    /// <summary>The member bot must be none of the test bots.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_member_bot_that_is_a_test_bot_is_left_alone()
    {
        LiveRestoreFake fake = new();
        fake.AddBot(Second);
        fake.Members[Second]["communication_disabled_until"] = DateTimeOffset.UtcNow.AddMinutes(5).ToString("o");

        var result = await fake.RunAsync([.. s_tokens[..1], ("CHORDLY_LIVE_MEMBER_TOKEN", LiveRestoreFake.TokenOf(Second))]);

        Assert.Empty(fake.Writes);
        Assert.Contains(result.Warnings, warning => warning.Contains("one account", StringComparison.Ordinal));
    }

    /// <summary>One bot under two numbers is a wrong secret, told before Discord is asked anything.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_same_bot_twice_stops_the_restore()
    {
        LiveRestoreFake fake = new();

        var refused = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync(("CHORDLY_LIVE_BOT_TOKEN_2", LiveRestoreFake.TokenOf(LiveRestoreFake.Bot))));

        Assert.StartsWith("Nothing was changed. CHORDLY_LIVE_BOT_TOKEN_2", refused.Message, StringComparison.Ordinal);
        Assert.Empty(fake.Handler.Requests);
    }

    /// <summary>A token that Discord refuses fails the restore, and the text says which secret to look at. The others still put the server back.</summary>
    /// <param name="status">Discord's answer.</param>
    /// <param name="problem">What is said of it.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Discord refuses its token.")]
    [InlineData(HttpStatusCode.Forbidden, "Discord does not let it do that (HTTP 403).")]
    public async Task A_refused_bot_fails_the_restore_and_names_its_secret(HttpStatusCode status, string problem)
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Server["name"] = "Test server chordly-live";
        second.Handler.Override = _ => new HttpResponseMessage(status);

        var result = await fake.RunAsync(s_tokens[..1]);

        Assert.Equal(
            [$"Test bot 2 cannot be used: {problem} Check the secret DISCORD_TEST_BOT_TOKEN_2 (the variable CHORDLY_LIVE_BOT_TOKEN_2) and the bot it belongs to."],
            result.Left);
        Assert.Equal("Test server", (string?)fake.Server["name"]);
    }

    /// <summary>One bot alone whose token is refused is told in the same words.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_only_bots_refused_token_names_its_secret()
    {
        LiveRestoreFake fake = new();
        fake.Handler.Override = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);

        var refused = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync());

        Assert.StartsWith("Nothing was changed. Test bot 1 cannot be used: Discord refuses its token. Check the secret DISCORD_TEST_BOT_TOKEN (", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A bot that Discord does not answer for is a warning, as long as another bot puts the server back.</summary>
    /// <param name="isTheFirst">Whether it is the first bot.</param>
    /// <param name="status">Discord's answer, or null for none.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(true, HttpStatusCode.BadGateway)]
    [InlineData(false, HttpStatusCode.InternalServerError)]
    [InlineData(false, HttpStatusCode.TooManyRequests)]
    [InlineData(false, null)]
    public async Task A_bot_without_an_answer_is_a_warning(bool isTheFirst, HttpStatusCode? status)
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Server["name"] = "Test server chordly-live";
        (isTheFirst ? fake.Handler : second.Handler).Override = _ => status is { } answer ? new HttpResponseMessage(answer) : throw new HttpRequestException("no answer");

        var result = await fake.RunAsync(s_tokens[..1]);

        Assert.Empty(result.Left);
        Assert.Equal("Test server", (string?)fake.Server["name"]);
        Assert.Contains($"::warning::Test bot {(isTheFirst ? 1 : 2)} was left alone, as Discord did not answer for it: ", result.Report(), StringComparison.Ordinal);
    }

    /// <summary>An answer that is wrong but no refusal fails the restore, names the bot, and is not called silence.</summary>
    /// <param name="status">The status of Discord's answer.</param>
    /// <param name="problem">What is said of it.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(HttpStatusCode.OK, "Discord sent no list.")]
    [InlineData(HttpStatusCode.NotFound, "HTTP 404")]
    public async Task A_bot_with_a_wrong_answer_fails_the_restore_by_its_number(HttpStatusCode status, string problem)
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Server["name"] = "Test server chordly-live";
        second.Handler.Override = _ => new HttpResponseMessage(status) { Content = new StringContent("{}") };

        var result = await fake.RunAsync(s_tokens[..1]);

        Assert.StartsWith("Test bot 2 was left alone: " + problem, Assert.Single(result.Left), StringComparison.Ordinal);
        Assert.Equal("Test server", (string?)fake.Server["name"]);
    }

    /// <summary>When Discord answers for no bot, nothing was put back, and the restore fails.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task No_answer_for_any_bot_fails_the_restore()
    {
        LiveRestoreFake fake = new();
        var second = fake.AddBot(Second);
        fake.Handler.Override = second.Handler.Override = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);

        var stopped = await Assert.ThrowsAsync<LiveRestoreException>(() => fake.RunAsync(s_tokens[..1]));

        Assert.StartsWith("Nothing was changed.", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("Test bot 1 was left alone", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("Test bot 2 was left alone", stopped.Message, StringComparison.Ordinal);
    }

    /// <summary>What each bot was refused is told of that bot, and one bot's refusal does not hide another's.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Each_bots_refusal_is_told_by_itself()
    {
        LiveRestoreFake fake = new();
        fake.AddBot(Second);
        foreach (var id in (ulong[])[LiveRestoreFake.Bot, Second])
        {
            fake.Lists[$"/applications/{id}/commands"].Add((JsonNode)new JsonObject { ["id"] = "71", ["name"] = "botname" });
            fake.Lists[$"/applications/{id}/emojis"].Add((JsonNode)new JsonObject { ["id"] = "72", ["name"] = "chordly_live" });
        }

        fake.Lists[s_server + "/channels"].Add((JsonNode)LiveRestoreFake.Channel("11", "chordly-live-text"));
        fake.Lists[s_server + "/channels"].Add((JsonNode)LiveRestoreFake.Channel("12", "chordly-live-hidden"));
        fake.SeenByOne["12"] = Second;
        fake.Refuse = request => request.Method != HttpMethod.Delete ? null
            : request.PathAndQuery.Contains(LiveRestoreFake.Text(Second), StringComparison.Ordinal) || request.PathAndQuery == "/channels/12" ? 2 : 1;

        var result = await fake.RunAsync(s_tokens[..1]);

        Assert.Equal(
            [
                "a channel of the live test that only test bot 2 sees: HTTP 403, Discord error 2",
                "a channel of the live test: HTTP 403, Discord error 1",
                "test bot 1's /botname command, which the live test registered: HTTP 403, Discord error 1",
                "test bot 1's application emoji of the live test: HTTP 403, Discord error 1",
                "test bot 2's /botname command, which the live test registered: HTTP 403, Discord error 2",
                "test bot 2's application emoji of the live test: HTTP 403, Discord error 2",
            ],
            result.Left.Order(StringComparer.Ordinal));
    }
}
