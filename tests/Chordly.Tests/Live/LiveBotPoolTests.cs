using System.Net;
using Chordly.Tests.Support;

namespace Chordly.Tests.Live;

/// <summary>Which test bots there are, and which of them a run uses.</summary>
public class LiveBotPoolTests
{
    private const string Guild = "100000000000000007";

    /// <summary>A bot's token, made up.</summary>
    /// <param name="number">The bot's number.</param>
    /// <returns>The token.</returns>
    private static string TokenOf(int number) => LiveRestoreFake.TokenOf(400000000000000000UL + (ulong)number);

    /// <summary>Only the bots that are set are there, under their own numbers. A gap is no matter.</summary>
    /// <param name="set">The numbers of the bots that are set.</param>
    [Theory]
    [InlineData]
    [InlineData(1)]
    [InlineData(1, 3)]
    [InlineData(2, 4)]
    [InlineData(1, 2, 3, 4)]
    public void The_bots_are_those_that_are_set(params int[] set)
    {
        var variables = set.ToDictionary(LiveTestBot.Variable, TokenOf);
        variables["CHORDLY_LIVE_BOT_TOKEN_5"] = TokenOf(5);

        var bots = LiveBotPool.Read(variables.GetValueOrDefault);

        Assert.Equal(set.Select(number => (number, TokenOf(number))), bots.Select(bot => (bot.Number, bot.Token)));
    }

    /// <summary>A secret that is not set reaches the test as an empty variable.</summary>
    [Fact]
    public void An_empty_variable_is_not_set()
        => Assert.Equal(1, Assert.Single(LiveBotPool.Read(name => name == LiveTestBot.Variable(1) ? TokenOf(1) : string.Empty)).Number);

    /// <summary>A token file wins over a token in the environment, which is then another bot's.</summary>
    /// <param name="number">The bot's number.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_token_file_wins_over_a_token_in_the_environment(int number)
    {
        var variable = LiveTestBot.Variable(number);
        Dictionary<string, string> variables = new() { [variable] = TokenOf(9), [variable + "_FILE"] = "bot.token" };

        var bot = Assert.Single(LiveBotPool.Read(variables.GetValueOrDefault, _ => TokenOf(number)));

        Assert.Equal(TokenOf(number), bot.Token);
    }

    /// <summary>A token file that gives no token is a mistake that is told, by the name of its variable.</summary>
    [Fact]
    public void A_file_without_a_token_is_not_passed_over()
    {
        var refused = Assert.Throws<InvalidOperationException>(
            () => LiveBotPool.Read(name => name == "CHORDLY_LIVE_BOT_TOKEN_3_FILE" ? "secret-place" : null, _ => throw new IOException("secret-place")));

        Assert.Contains("CHORDLY_LIVE_BOT_TOKEN_3_FILE", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-place", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>One bot under two numbers would share its limits, so it is told, without the token.</summary>
    [Fact]
    public void The_same_bot_twice_is_refused()
    {
        var other = TokenOf(1).Replace("abcdef", "ghijkl", StringComparison.Ordinal);
        Dictionary<string, string> variables = new() { [LiveTestBot.Variable(1)] = TokenOf(1), [LiveTestBot.Variable(3)] = other };

        var refused = Assert.Throws<InvalidOperationException>(() => LiveBotPool.Read(variables.GetValueOrDefault));

        Assert.Contains(LiveTestBot.Variable(3), refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(other, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>Runs take the bots in turn and begin again after the last. Without a number, the first is asked first.</summary>
    /// <param name="turn">The variable's value.</param>
    /// <param name="count">How many bots there are.</param>
    /// <param name="start">Index of the first to ask.</param>
    [Theory]
    [InlineData("2", 4, 2)]
    [InlineData("3", 4, 3)]
    [InlineData("4", 4, 0)]
    [InlineData("5", 4, 1)]
    [InlineData("5", 3, 2)]
    [InlineData("5", 1, 0)]
    [InlineData("5", 0, 0)]
    [InlineData(null, 4, 0)]
    [InlineData("", 4, 0)]
    [InlineData("-1", 4, 0)]
    [InlineData("two", 4, 0)]
    public void The_number_of_the_run_says_where_to_start(string? turn, int count, int start)
        => Assert.Equal(start, LiveBotPool.Start(name => name == LiveBotPool.StartVariable ? turn : null, count));

    /// <summary>The first bot that has enough is used, and no bot after it is asked for a role.</summary>
    /// <param name="start">Index of the first to ask.</param>
    /// <param name="chosen">The number of the bot that is used.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    [InlineData(3, 4)]
    public async Task The_run_uses_the_bot_it_starts_at(int start, int chosen)
    {
        Pool pool = new([240, 240, 240, 240]);

        var choice = await pool.ChooseAsync(start);

        Assert.Equal(chosen, choice.Bot.Number);
        Assert.Equal([chosen], pool.Asked);
        Assert.Null(choice.NoRun);
        Assert.Equal($"This run used test bot {chosen}, of 4 that are set.", choice.Report());
    }

    /// <summary>With too few roles the next in the circle is asked, and after the last comes the first.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task The_circle_goes_on_after_the_last_bot()
    {
        Pool pool = new([5, 240, 240, 4]);

        var choice = await pool.ChooseAsync(start: 3);

        Assert.Equal([4, 1, 2], pool.Asked);
        Assert.Equal(2, choice.Bot.Number);
        Assert.Contains("Not test bot 4: Discord lets the test bot make 4 more roles", choice.Report(), StringComparison.Ordinal);
        Assert.Contains("Not test bot 1: Discord lets the test bot make 5 more roles", choice.Report(), StringComparison.Ordinal);
    }

    /// <summary>With numbers missing, the circle is that of the bots there are, and each keeps its number.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_gap_in_the_numbers_is_stepped_over()
    {
        Pool pool = new([240, null, 3, null]);

        var choice = await pool.ChooseAsync(LiveBotPool.Start(_ => "3", 2));

        Assert.Equal([3, 1], pool.Asked);
        Assert.Equal(1, choice.Bot.Number);
        Assert.Contains("of 2 that are set", choice.Report(), StringComparison.Ordinal);
    }

    /// <summary>With one bot everything is as it was: it is asked once, wherever the run starts.</summary>
    /// <param name="left">How many roles it can make.</param>
    /// <param name="runs">Whether the run goes on.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(LiveRoleLimits.NewNeeded, true)]
    [InlineData(LiveRoleLimits.NewNeeded - 1, false)]
    public async Task One_bot_alone_is_asked_once(int left, bool runs)
    {
        Pool pool = new([left]);

        var choice = await pool.ChooseAsync(LiveBotPool.Start(_ => "7", 1));

        Assert.Equal([1], pool.Asked);
        Assert.Equal(runs, choice.NoRun is null);
    }

    /// <summary>When all are used up, the run ends and says of each bot, by number, how many roles it has left.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task All_used_up_says_what_each_has_left()
    {
        Pool pool = new([1, 2, 3, 0]);

        var choice = await pool.ChooseAsync(start: 1);

        Assert.Equal([2, 3, 4, 1], pool.Asked);
        Assert.Matches("test bot 1: .*make 1 more roles.*test bot 2: .*make 2 more roles.*test bot 3: .*make 3 more roles.*test bot 4: .*make 0 more roles", choice.NoRun);
        Assert.Equal(choice.NoRun, choice.Report());
        await using var server = await TestMcpServer.StartAsync(new FakeDiscordHandler(), "1");
        var ended = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => LiveSmokeTests.RequireRoles(LiveRun.ForUnitTest(server.Client), choice));
        Assert.Contains(choice.NoRun!, ended.Message, StringComparison.Ordinal);
    }

    /// <summary>A bot that lacks only edits of roles gives way to one that has both, and is used when there is none.</summary>
    /// <param name="others">How many roles the other bot can make.</param>
    /// <param name="chosen">The number of the bot that is used.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData(240, 2)]
    [InlineData(3, 1)]
    public async Task Too_few_edits_are_the_second_best(int others, int chosen)
    {
        Pool pool = new([240, others]);
        pool.Edits[1] = 3;

        var choice = await pool.ChooseAsync(start: 0);

        Assert.Equal(chosen, choice.Bot.Number);
        Assert.Null(choice.NoRun);
    }

    /// <summary>A token that Discord refuses ends the run by the bot's number, before another bot is asked.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_refused_token_ends_the_run()
    {
        Pool pool = new([240, 240, 240]);
        pool.Servers[2] = new(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"message":"401: Unauthorized","code":0}""") };

        var ended = await Assert.ThrowsAsync<InvalidOperationException>(() => pool.ChooseAsync(start: 1));

        Assert.Equal(
            "Test bot 2 cannot be used: Discord refuses its token. Check the secret DISCORD_TEST_BOT_TOKEN_2 (the variable CHORDLY_LIVE_BOT_TOKEN_2) and the bot it belongs to.",
            ended.Message);
        Assert.Empty(pool.Asked);
    }

    /// <summary>What is no token at all ends the run too, without being sent or said.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task What_is_no_token_ends_the_run()
    {
        var ended = await Assert.ThrowsAsync<InvalidOperationException>(
            () => LiveBotPool.ChooseAsync([new LiveTestBot(3, "something else")], 0, Guild, "a role", _ => throw new InvalidOperationException("asked")));

        Assert.Contains("Test bot 3 cannot be used", ended.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("something else", ended.Message, StringComparison.Ordinal);
    }

    /// <summary>A bot in another server ends the run before it changes anything, and the server is not named.</summary>
    /// <param name="servers">The servers it is in.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"id":"555555555555555555"}]""")]
    [InlineData("""[{"id":"100000000000000007"},{"id":"555555555555555555"}]""")]
    public async Task A_bot_in_another_server_ends_the_run(string servers)
    {
        Pool pool = new([240, 240]);
        pool.Servers[1] = new(HttpStatusCode.OK) { Content = new StringContent(servers) };

        var ended = await Assert.ThrowsAsync<InvalidOperationException>(() => pool.ChooseAsync(start: 0));

        Assert.Empty(pool.Asked);
        Assert.Contains("Test bot 1", ended.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("5555", ended.Message, StringComparison.Ordinal);
    }

    /// <summary>A request that fails for another reason passes the bot over, and says so.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task A_bot_that_gets_no_answer_is_passed_over()
    {
        Pool pool = new([240, 240]);
        pool.Servers[1] = new(HttpStatusCode.BadGateway);

        var choice = await pool.ChooseAsync(start: 0);

        Assert.Equal(2, choice.Bot.Number);
        Assert.Contains("Not test bot 1: it could not be asked which servers it is in: HTTP 502", choice.Report(), StringComparison.Ordinal);
    }

    /// <summary>A bot that may not make or edit roles, or whose token is refused there, is set up wrong for good, so it ends the run and is not passed over.</summary>
    /// <param name="method">The request that is refused.</param>
    /// <param name="status">Discord's answer.</param>
    /// <param name="problem">What is said of it.</param>
    /// <returns>A task.</returns>
    [Theory]
    [InlineData("POST", HttpStatusCode.Forbidden, "it may not make or edit roles (HTTP 403")]
    [InlineData("PATCH", HttpStatusCode.Forbidden, "it may not make or edit roles (HTTP 403")]
    [InlineData("POST", HttpStatusCode.Unauthorized, "Discord refuses its token.")]
    public async Task A_bot_that_is_refused_for_roles_ends_the_run(string method, HttpStatusCode status, string problem)
    {
        Pool pool = new([240, 240]);
        pool.Roles[(1, method)] = status;

        var ended = await Assert.ThrowsAsync<InvalidOperationException>(() => pool.ChooseAsync(start: 0));

        Assert.StartsWith("Test bot 1 cannot be used: " + problem, ended.Message, StringComparison.Ordinal);
        Assert.Contains("DISCORD_TEST_BOT_TOKEN (the variable CHORDLY_DISCORD_TOKEN)", ended.Message, StringComparison.Ordinal);
    }

    /// <summary>An error of Discord's own about the role passes the bot over, as it is not the bot's fault.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task An_error_about_the_role_passes_the_bot_over()
    {
        Pool pool = new([240, 240]);
        pool.Roles[(1, "POST")] = HttpStatusCode.InternalServerError;

        var choice = await pool.ChooseAsync(start: 0);

        Assert.Equal(2, choice.Bot.Number);
        Assert.Contains("Not test bot 1: Discord did not say how many roles it can make: HTTP 500", choice.Report(), StringComparison.Ordinal);
    }

    /// <summary>The IDs of all the bots are read from their tokens.</summary>
    [Fact]
    public void The_ids_are_those_of_every_bot_that_is_set()
    {
        Dictionary<string, string> variables = new() { [LiveTestBot.Variable(1)] = TokenOf(1), [LiveTestBot.Variable(3)] = TokenOf(3) };

        Assert.Equal(["400000000000000001", "400000000000000003"], LiveBotPool.Ids(variables.GetValueOrDefault));
    }

    /// <summary>With no bot there is nothing to run with.</summary>
    /// <returns>A task.</returns>
    [Fact]
    public async Task Without_a_bot_the_run_says_what_to_set()
        => Assert.Contains("CHORDLY_DISCORD_TOKEN", (await Assert.ThrowsAsync<InvalidOperationException>(() => new Pool([]).ChooseAsync(start: 0))).Message, StringComparison.Ordinal);

    /// <summary>Test bots, each with a made-up Discord of its own.</summary>
    /// <param name="left">How many roles each can make, by number; null for a number that is not set.</param>
    private sealed class Pool(int?[] left)
    {
        /// <summary>How many edits of roles a bot can make, by its number. Enough when it is not here.</summary>
        public Dictionary<int, int> Edits { get; } = [];

        /// <summary>What a bot is told of its servers, by its number. The test server alone when it is not here.</summary>
        public Dictionary<int, HttpResponseMessage> Servers { get; } = [];

        /// <summary>What a bot is answered to a request about a role, by its number and the method. It is taken when it is not here.</summary>
        public Dictionary<(int Number, string Method), HttpStatusCode> Roles { get; } = [];

        /// <summary>The numbers of the bots that made a role, in order.</summary>
        public List<int> Asked { get; } = [];

        /// <summary>Chooses one of them.</summary>
        /// <param name="start">Index of the first to ask.</param>
        /// <returns>The choice.</returns>
        public Task<LiveBotChoice> ChooseAsync(int start)
            => LiveBotPool.ChooseAsync(
                [.. Enumerable.Range(1, left.Length).Where(number => left[number - 1] is not null).Select(number => new LiveTestBot(number, TokenOf(number)))],
                start,
                Guild,
                "a role",
                bot => new LiveLimits(new FakeDiscordHandler { Override = request => Answer(bot.Number, request) }));

        /// <summary>Answers one request of a bot.</summary>
        /// <param name="number">The bot's number.</param>
        /// <param name="request">The request.</param>
        /// <returns>The answer.</returns>
        private HttpResponseMessage Answer(int number, FakeDiscordHandler.Recorded request)
        {
            if (request.PathAndQuery == "/users/@me/guilds")
            {
                return Servers.GetValueOrDefault(number) ?? new(HttpStatusCode.OK) { Content = new StringContent($$"""[{"id":"{{Guild}}"}]""") };
            }

            if (request.Method == HttpMethod.Post)
            {
                Asked.Add(number);
            }

            if (Roles.TryGetValue((number, request.Method.Method), out var refused))
            {
                return new(refused) { Content = new StringContent("""{"message":"Refused","code":0}""") };
            }

            var remaining = request.Method == HttpMethod.Post ? left[number - 1] : Edits.GetValueOrDefault(number, 900);
            return LiveRoleLimitsTests.Answer(HttpStatusCode.OK, $"{remaining}");
        }
    }
}
