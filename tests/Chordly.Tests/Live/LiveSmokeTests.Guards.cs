using System.Globalization;
using System.Net;
using Chordly.Identity;
using NetCord;
using NetCord.Rest;
using GuildId = Chordly.Common.Snowflake<Chordly.Common.GuildKind>;

namespace Chordly.Tests.Live;

/// <summary>
/// The safety settings, the HTTP transport, the commands and the start-up features, each with a server process of its own where it
/// needs other settings.
/// </summary>
public partial class LiveSmokeTests
{
    /// <summary>A reason for the audit log that is not plain ASCII, which has to be escaped on the way to Discord.</summary>
    internal const string GuardsReason = "Aufgeräumt ✓ chordly guards";

    /// <summary>The name that a server is told to put back at the start.</summary>
    private const string StoredNickname = LiveGuards.Prefix + "-name";

    private const string OnlineChannel = LiveGuards.Prefix + "-online";

    /// <summary>How long a server gets to say something, such as that it is connected.</summary>
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(40);

    private static async Task CoverGuardsAsync(LiveRun run, string bot)
    {
        var category = IdIn(await run.CallAsync("save_channel", "a category for the safety checks", ("name", LiveGuards.Prefix + "-category"), ("type", "category")));
        var channel = IdIn(await run.CallAsync("save_channel", "a channel for the safety checks", ("name", LiveGuards.Prefix + "-text"), ("type", "text"), ("categoryId", category)));
        if (channel is null)
        {
            return; // the failed call is in the report, and the sweep removes the category
        }

        var message = IdIn(await run.CallAsync("send_message", "a message for the safety checks", ("channelId", channel), ("content", LiveGuards.Text)), MessageId());
        var hook = await run.CallAsync("save_webhook", "a webhook for the safety checks", ("channelId", channel), ("name", LiveGuards.Prefix + "-hook"));
        var invite = IdIn(await run.CallAsync("create_invite", "an invite for the safety checks", ("channelId", channel), ("maxAge", 600)), InviteCode());
        if (message is not null && IdIn(hook) is { } hookId && IdIn(hook, HookUrl()) is { } hookUrl && invite is not null)
        {
            var seed = new LiveSeed(run.GuardedServerId, channel, message, hookId, hookUrl, invite);
            await AttemptAsync(run, "preview mode", "changes nothing", () => PreviewChangesNothingAsync(run, seed));
            await AttemptAsync(run, "allowed servers", "another server is refused", () => OtherServersAsync(run, seed));
        }

        await run.StoppedAsync(null, new("send_message", "direct messages off", [LiveGuards.NoDirectMessages], ("userId", NoSuchId), ("content", LiveGuards.Unwanted)));
        await run.StoppedAsync(null, new("read_messages", "direct messages off", [LiveGuards.NoDirectMessages], ("userId", NoSuchId)));
        await AttemptAsync(run, "http", "one read and one write", () => HttpAsync(run, channel));
        await AttemptAsync(run, "container image", "one read and one write", () => ContainerAsync(run, channel));
        await AttemptAsync(run, "--print-invite", "the application ID", () => PrintInviteAsync(run, bot));
        await AttemptAsync(run, "start-up", "a token Discord does not know", () => RejectedTokenAsync(run));
        await AttemptAsync(run, "confirmation", "declined and accepted", () => ConfirmationAsync(run, channel));
        await AttemptAsync(run, "/botname", "registered", () => BotNameAsync(run, bot));

        await run.RemoveAsync("delete_channel", "the channel of the safety checks, with a reason", ("channelId", channel), ("reason", GuardsReason));
        await run.ExpectAsync("get_audit_log", "a reason that is not plain ASCII", ["reason: " + GuardsReason], ("actionType", "ChannelDelete"), ("targetId", channel), ("limit", 1));
        if (category is not null)
        {
            await run.RemoveAsync("delete_channel", "the category of the safety checks", ("channelId", category));
        }
    }

    /// <summary>Runs one group of checks. A fault in it is one failed line, so that the rest of the run still happens.</summary>
    private static async Task AttemptAsync(LiveRun run, string what, string step, Func<Task> checks)
    {
        try
        {
            await checks();
        }
        catch (Exception e) when (!LiveStop.Token.IsCancellationRequested)
        {
            run.Fail(what, step, LiveGuards.Note(e));
        }
    }

    private static async Task PreviewChangesNothingAsync(LiveRun run, LiveSeed seed)
    {
        foreach (var held in LiveGuards.HeldBack(seed, DateTimeOffset.UtcNow.AddDays(3)))
        {
            await run.HeldBackAsync(held);
        }
    }

    /// <summary>A server that may only act in another server, whose ID is made up, so nothing at all is in its reach.</summary>
    private static async Task OtherServersAsync(LiveRun run, LiveSeed seed)
    {
        await using var server = await run.ServeAsync("chordly-elsewhere",
        [
            ("CHORDLY_ALLOWED_GUILD_IDS", NoSuchId),
            ("CHORDLY_DISCORD_GUILD_ID", null),
            ("Discord__DefaultGuildId", null), // the same setting in the host's own form
            ("CHORDLY_DIRECT_MESSAGES", null),
            ("Discord__DirectMessages", null),
        ]);
        foreach (var call in LiveGuards.Elsewhere(seed))
        {
            await run.StoppedAsync(server.Client, call);
        }

        await run.AnswersAsync(server.Client, new("get_bot_identity", "another server allowed: the test server is not listed", ["Servers (0):"], ("include", "servers")));
        await run.LacksAsync("read_messages", "nothing was posted by the server that may not", [LiveGuards.Unwanted], ("channelId", seed.Channel));
        await run.LacksAsync("list_roles", "nor was a role made", [LiveGuards.Unwanted]);
    }

    private static async Task HttpAsync(LiveRun run, string channel)
    {
        var token = LiveHttp.NewToken();
        var data = Directory.CreateTempSubdirectory("chordly-live-");
        try
        {
            await using var server = LiveProcess.StartChordly([], run.EnvironmentWith(data.FullName, LiveHttp.Settings(token)));
            if (LiveHttp.AddressIn(await server.Log.WaitAsync(LiveHttp.Listening, s_patience)) is { } address)
            {
                await OverHttpAsync(run, "over HTTP", address, token, channel);
            }
            else
            {
                run.Fail("http", "start", "The server did not say where it listens.");
            }
        }
        finally
        {
            data.Delete(recursive: true);
        }
    }

    /// <summary>The same calls against the container image, when the run was given one. The workflow builds it.</summary>
    private static async Task ContainerAsync(LiveRun run, string channel)
    {
        if (Environment.GetEnvironmentVariable("CHORDLY_LIVE_IMAGE") is not { Length: > 0 } image)
        {
            run.Skip("container image", "CHORDLY_LIVE_IMAGE names no image");
            return;
        }

        var token = LiveHttp.NewToken();
        var environment = LiveContainer.EnvironmentFor(run.EnvironmentWith(string.Empty), LiveBot.Token(Environment.GetEnvironmentVariable), token);
        await using var container = await LiveContainer.StartAsync(image, environment);
        if (!await LiveHttp.HealthyAsync(container.Address, s_patience))
        {
            run.Fail("container image", "start", "The server in the container does not answer.");
            return;
        }

        run.Check("container image", "its own health check", await container.HealthCheckAsync() == 0, "The health check says it is not healthy.");
        await OverHttpAsync(run, "in the container", container.Address, token, channel);
    }

    /// <summary>What a server that listens over HTTP must do: refuse a caller without its token, and read and write for one with it.</summary>
    private static async Task OverHttpAsync(LiveRun run, string where, Uri address, string token, string channel)
    {
        var none = await LiveHttp.StatusAsync(address, token: null);
        run.Check("http", $"{where}, no token", none == HttpStatusCode.Unauthorized, $"The answer is {(int)none}, not 401.");
        var wrong = await LiveHttp.StatusAsync(address, LiveHttp.NewToken());
        run.Check("http", $"{where}, a wrong token", wrong == HttpStatusCode.Unauthorized, $"The answer is {(int)wrong}, not 401.");

        await using var client = await LiveHttp.ConnectAsync(address, token);
        await run.AnswersAsync(client, new("get_channel", $"{where}, a read", [LiveGuards.Prefix + "-text"], ("channelId", channel)));
        var text = $"chordly live test, {where}";
        await run.AnswersAsync(client, new("send_message", $"{where}, a write", ["Message sent successfully"], ("channelId", channel), ("content", text)));
        await run.ExpectAsync("read_messages", $"{where}, what it wrote", [text], ("channelId", channel), ("count", 5));
    }

    /// <summary>The link names the application by the ID in the token, which has to be the one Discord knows it by.</summary>
    private static async Task PrintInviteAsync(LiveRun run, string bot)
    {
        using var rest = LiveBot.CreateClient();
        var application = (await rest.GetCurrentApplicationAsync(cancellationToken: LiveStop.Token)).Id.ToString(CultureInfo.InvariantCulture);
        var problem = LiveGuards.ExitProblem(await run.CommandAsync(["--print-invite"]), 0, [$"client_id={application}&"]);
        run.Check("--print-invite", "names the bot's application", problem is null, problem ?? string.Empty);
        run.Check("--print-invite", "the application and the bot share one ID", application == bot, "The bot's user ID is not its application ID.");
    }

    /// <summary>One start with a token that belongs to no bot. Discord counts rejected tokens, so this is done once.</summary>
    private static async Task RejectedTokenAsync(LiveRun run)
    {
        var token = LiveGuards.MadeUpToken();
        var exit = await run.CommandAsync([], ("CHORDLY_DISCORD_TOKEN", token), ("CHORDLY_DISCORD_TOKEN_FILE", null));
        var problem = LiveGuards.ExitProblem(exit, 1, LiveGuards.TokenRejected);
        run.Check("start-up", "a token Discord does not know", problem is null, problem ?? string.Empty);
        run.Check("start-up", "the rejected token is not repeated", !(exit.Output + exit.Error).Contains(token, StringComparison.Ordinal), "The server wrote the token.");
    }

    private static async Task DoctorAsync(LiveRun run)
    {
        var healthy = LiveGuards.ExitProblem(await run.CommandAsync(["--doctor"]), 0, LiveGuards.Healthy);
        run.Check("--doctor", "a bot that has all it needs", healthy is null, healthy ?? string.Empty);

        using var intent = LiveIntent.ForTestBot();
        using var rest = LiveBot.CreateClient();
        try
        {
            await intent.SetAsync(on: false);
            await UntilAsync(async () => !((await rest.GetCurrentApplicationAsync(cancellationToken: LiveStop.Token)).Flags ?? 0).HasFlag(ApplicationFlags.GatewayGuildUsersLimited));
            var without = LiveGuards.ExitProblem(await run.CommandAsync(["--doctor"]), 0, LiveGuards.WithoutIntent);
            run.Check("--doctor", "the Server Members intent off", without is null, without ?? string.Empty);
        }
        finally
        {
            await intent.SetAsync(on: true);
        }

        var listsAgain = await UntilAsync(async () => !(await run.QuietAsync("get_members", ("limit", 1))).Contains("Server Members intent", StringComparison.Ordinal));
        run.Check("--doctor", "the intent is on again", listsAgain, "Members still cannot be listed.");
    }

    /// <summary>A server that asks before it does something destructive: a no leaves the message there, and a yes deletes it.</summary>
    private static async Task ConfirmationAsync(LiveRun run, string channel)
    {
        const string Text = "chordly live test, to be confirmed";
        var message = IdIn(await run.CallAsync("send_message", "a message to confirm the deletion of", ("channelId", channel), ("content", Text)), MessageId());
        if (message is null)
        {
            return; // the failed call is in the report
        }

        (string, object?)[] which = [("channelId", channel), ("messageId", message)];
        var person = new LiveConfirmation();
        await using var server = await run.ServeAsync("chordly-confirm", [("CHORDLY_CONFIRM_DESTRUCTIVE", "true")], person.Options);
        await run.StoppedAsync(server.Client, new("delete_message", "the person says no", LiveGuards.Declined, which));
        run.Check("delete_message", "the person was asked", person.Asked is [var question] && question.StartsWith("Run delete_message with ", StringComparison.Ordinal), "There was not one question that names the tool.");
        await run.ExpectAsync("read_messages", "still there after a no", [Text], which);

        person.Accepts = true;
        await run.AnswersAsync(server.Client, new("delete_message", "the person says yes", ["Message deleted successfully."], which));
        await run.RefusalAsync("read_messages", "gone after a yes", "the message was deleted once the deletion was confirmed.", ["Discord error 10008"], which);
    }

    /// <summary>The check of the bot's presence, with a channel of its own to read. Nothing may have connected the bot or the member bot before it.</summary>
    private static async Task ShownOnlineAsync(LiveRun run)
    {
        var channel = IdIn(await run.CallAsync("save_channel", "a channel to read while online", ("name", OnlineChannel), ("type", "text")));
        if (channel is null)
        {
            return; // the failed call is in the report
        }

        await AttemptAsync(run, "presence", "shown online", () => run.Turns.TakeAsync(LiveTurns.Connection, () => PresenceAsync(run, channel)));
        await run.RemoveAsync("delete_channel", "the channel to read while online", ("channelId", channel));
    }

    /// <summary>Starts a server that connects to the gateway, once it is the bot's turn, and waits until it says a line.</summary>
    /// <returns>The server, for the caller to dispose, and whether it said the line.</returns>
    private static Task<(LiveServer Server, bool Said)> ConnectedAsync(LiveRun run, string line, Func<Task<LiveServer>> start) => run.Gateway.ConnectAsync(async () =>
    {
        var server = await start();
        try
        {
            return (server, await server.Log.WaitAsync(line, s_patience) is not null);
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }
    });

    /// <summary>
    /// The bot shown as online. Discord tells a bot nothing of its own presence over REST, so what is looked at is how many members of
    /// the server are online: one more once the server has connected.
    /// </summary>
    private static async Task PresenceAsync(LiveRun run, string channel)
    {
        using var rest = LiveBot.CreateClient();
        var before = await OnlineAsync(rest, run);
        var (server, connected) = await ConnectedAsync(run, "The bot is shown as online (gateway connection, no intents).", () => run.ServeAsync("chordly-presence",
        [
            ("CHORDLY_PRESENCE_ENABLED", "true"),
            ("CHORDLY_PRESENCE_STATUS", null),
            ("CHORDLY_PRESENCE_ACTIVITY", null),
            ("CHORDLY_PRESENCE_HOLD_SECONDS", null),
            ("Logging__LogLevel__Chordly.Presence", "Debug"),
        ]));
        await using var _ = server;
        run.Check("presence", "connects to the gateway", connected, "The server did not say that the bot is shown as online.");
        if (!connected)
        {
            return;
        }

        async Task<bool> OneMoreAsync() => await OnlineAsync(rest, run) > before;
        run.Check("presence", "Discord counts the bot as online", await UntilAsync(OneMoreAsync) || await UntilAsync(OneMoreAsync), "The server has no more members online than before.");

        // With no fixed text the status follows the tools: a read shows within a few seconds.
        await run.AnswersAsync(server.Client, new("get_channel", "a read while the bot is online", [OnlineChannel], ("channelId", channel)));
        run.Check("presence", "the status follows a read", await server.Log.WaitAsync("Status is now Read: ", s_patience) is not null, "The status did not change.");
    }

    private static async Task<int> OnlineAsync(RestClient rest, LiveRun run)
        => (await rest.GetGuildAsync(ulong.Parse(run.GuardedServerId, CultureInfo.InvariantCulture), withCounts: true, cancellationToken: LiveStop.Token)).ApproximatePresenceCount ?? 0;

    /// <summary>
    /// The slash command as Discord keeps it, and what a server does about it at the start. The bot's own commands and its nickname are
    /// put back.
    /// </summary>
    private static async Task BotNameAsync(LiveRun run, string bot)
    {
        using var rest = LiveBot.CreateClient();
        var application = await rest.GetCurrentApplicationAsync(cancellationToken: LiveStop.Token);
        var guild = ulong.Parse(run.GuardedServerId, CultureInfo.InvariantCulture);
        var nickname = (await rest.GetGuildUserAsync(guild, ulong.Parse(bot, CultureInfo.InvariantCulture), cancellationToken: LiveStop.Token)).Nickname;
        if (nickname == StoredNickname)
        {
            nickname = null; // left by a run that was stopped
        }

        var commands = new LiveCommands(rest, application.Id);
        var before = await commands.ReadAsync();
        try
        {
            await commands.WriteAsync([]);
            var (preview, listening) = await ConnectedAsync(
                run, "Listening for the /botname command (gateway, no intents).", () => run.ServeAsync("chordly-botname-preview", [("CHORDLY_COMMANDS_ENABLED", "true"), ("CHORDLY_PREVIEW", "true")]));
            await using (preview)
            {
                var listens = listening
                    && preview.Log.Find("WARNING: the /botname command was not registered, because preview mode (CHORDLY_PREVIEW) is on.") is not null;
                run.Check("/botname", "preview mode says it was not registered", listens, "The server did not say so.");
                run.Check("/botname", "preview mode registers nothing", await commands.ReadAsync() is [], "The bot has a command.");
            }

            var (server, registered) = await ConnectedAsync(run, "The /botname command is registered and listening (gateway, no intents).", () => run.ServeAsync(
                "chordly-botname",
                [("CHORDLY_COMMANDS_ENABLED", "true"), ("CHORDLY_COMMANDS_ENFORCE_IDENTITY", "true")],
                prepare: data => new IdentityStore(data).Update(new GuildId(guild), _ => new StoredIdentity(StoredNickname, null))));
            await using var _ = server;
            run.Check("/botname", "registers and listens", registered, "The server did not say so.");
            var problem = LiveCommands.BotNameProblem(await commands.ReadAsync());
            run.Check("/botname", "as Discord keeps it", problem is null, problem ?? string.Empty);

            var restored = await server.Log.WaitAsync("Restored the stored bot identity in 1 server(s).", s_patience) is not null;
            run.Check("/botname", "puts the stored name back at the start", restored, "The server did not say so.");
            await run.ExpectAsync("get_bot_identity", "the stored name is back", [": " + StoredNickname]);
        }
        finally
        {
            // Both are tried, whatever becomes of the other. A failure of either is a failed line.
            await LiveStop.PutBackAsync(() => AttemptAsync(run, "/botname", "put the bot's commands back", async () =>
            {
                await commands.WriteAsync(before);
                var after = LiveCommands.Names(await commands.ReadAsync());
                run.Check("/botname", "the bot's commands are as they were", after == LiveCommands.Names(before), "They are not.");
            }));
            await LiveStop.PutBackAsync(() => AttemptAsync(run, "/botname", "put the bot's nickname back", async () =>
            {
                var member = await rest.ModifyCurrentGuildUserAsync(guild, options => options.Nickname = nickname ?? string.Empty, cancellationToken: CancellationToken.None);
                run.Check("/botname", "the bot's nickname is as it was", (member.Nickname ?? string.Empty) == (nickname ?? string.Empty), "It is not.");
            }));
        }
    }
}
