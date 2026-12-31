using System.Globalization;
using System.Text;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>A call to a tool, and what its answer must hold.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="Step">What is tried, for the report.</param>
/// <param name="Expected">The texts the answer must hold.</param>
/// <param name="Arguments">The tool's arguments.</param>
internal sealed record LiveCall(string Tool, string Step, string[] Expected, params (string Name, object? Value)[] Arguments);

/// <summary>A change made in preview mode, and the read that shows it did not happen.</summary>
/// <param name="Change">The change; what is expected of it is always the same.</param>
/// <param name="Read">The read, with what must still be there.</param>
/// <param name="Unwanted">What the read would hold if the change had happened, or null when it would only lack something.</param>
internal sealed record LiveHeld(LiveCall Change, LiveCall Read, string? Unwanted);

/// <summary>What the live run made for the checks of the safety settings.</summary>
/// <param name="Guild">ID of the test server.</param>
/// <param name="Channel">ID of the channel.</param>
/// <param name="Message">ID of the message in it.</param>
/// <param name="Webhook">ID of the channel's webhook.</param>
/// <param name="WebhookUrl">The webhook's address, which is a secret.</param>
/// <param name="Invite">Code of an invite to the channel.</param>
internal sealed record LiveSeed(string Guild, string Channel, string Message, string Webhook, string WebhookUrl, string Invite);

/// <summary>
/// The calls of the live run that Chordly's own safety settings must stop, the texts it looks for, and what an answer means. The unit
/// tests make the same calls against a fake Discord.
/// </summary>
internal static class LiveGuards
{
    /// <summary>The start of every name the checks give something.</summary>
    public const string Prefix = "chordly-live-guards";

    /// <summary>The text of the message that must stay as it is.</summary>
    public const string Text = "chordly live test, guarded";

    /// <summary>What nothing on the server may be called or hold: every change that must be stopped carries it.</summary>
    public const string Unwanted = "chordly-live-held-back";

    /// <summary>The same for an emoji, sticker or sound, whose name takes no dash.</summary>
    public const string UnwantedExpression = "chordly_live_held";

    /// <summary>An ID that belongs to nothing.</summary>
    public const string NoSuchId = "100000000000000001";

    /// <summary>What Chordly says when a request is for a server that is not on the list.</summary>
    public const string OtherServer = "That is outside the servers in CHORDLY_ALLOWED_GUILD_IDS, so nothing was sent to it.";

    /// <summary>What Chordly says when direct messages are off.</summary>
    public const string NoDirectMessages = "Direct messages are not allowed here (CHORDLY_DIRECT_MESSAGES), so nothing was sent.";

    /// <summary>What Chordly says when the person does not confirm a deletion.</summary>
    public static readonly string[] Declined = ["The person did not confirm delete_message (decline), so it was not run. Nothing was changed."];

    private const string PreviewText = "Preview mode (CHORDLY_PREVIEW): nothing was changed";

    /// <summary>What the doctor must say of the test bot, which has all it needs.</summary>
    public static readonly string[] Healthy =
    [
        "  ok       Token: signed in as bot '", "  ok       Message Content intent: on.", "  ok       Server Members intent: on.",
        "  ok       Servers: the bot is in 1.", "  ok       Permissions: every one the ", "Result: 0 problem(s), 0 warning(s). Nothing was changed.",
    ];

    /// <summary>What the doctor must say while the Server Members intent is off.</summary>
    public static readonly string[] WithoutIntent =
    [
        "  warning  Server Members intent: off. get_members can still search by name, but it cannot list members.",
        "Result: 0 problem(s), 1 warning(s). Nothing was changed.",
    ];

    /// <summary>What the server must say at the start when Discord does not know its token.</summary>
    public static readonly string[] TokenRejected =
        ["ERROR: Discord rejected CHORDLY_DISCORD_TOKEN (invalid, reset or revoked).", "The MCP server cannot start."];

    /// <summary>Changes for a server in preview mode: with a JSON body, with a form, with no body, and the ones Chordly writes by hand.</summary>
    /// <param name="seed">What they are tried on.</param>
    /// <param name="start">When an event would start.</param>
    /// <returns>The changes, each with the read that shows it did not happen.</returns>
    public static LiveHeld[] HeldBack(LiveSeed seed, DateTimeOffset start)
    {
        var channel = ("channelId", (object?)seed.Channel);
        var message = ("messageId", (object?)seed.Message);
        var latest = Read("read_messages", [Text], channel, ("count", 10));
        var one = Read("read_messages", [Text], channel, message);
        return
        [
            new(Change("send_message", "a message", channel, ("content", Unwanted)), latest, Unwanted),
            new(Change("edit_message", "an edit", channel, message, ("content", Unwanted)), one, Unwanted),
            new(Change("add_reaction", "a reaction, which has no body", channel, message, ("emoji", "👍")), one, "Reactions:"),
            new(Change("delete_message", "a deletion", channel, message), one, null),
            new(Change("send_webhook_message", "a webhook's message", ("webhookUrl", seed.WebhookUrl), ("message", Unwanted)), latest, Unwanted),
            new(Change("save_webhook", "a webhook's new name", ("webhookId", seed.Webhook), ("name", Unwanted)), Read("get_webhooks", [Prefix + "-hook"], channel), Unwanted),
            new(Change("save_channel", "a topic", channel, ("topic", Unwanted)), Read("get_channel", [Prefix + "-text"], channel), Unwanted),
            new(Change("delete_channel", "a channel's deletion", channel), Read("get_channel", [Prefix + "-text"], channel), null),
            new(Change("save_role", "a new role", ("name", Unwanted)), Read("list_roles", []), Unwanted),
            new(
                Change("save_expression", "a new sticker, which is sent as a form", ("kind", "sticker"), ("name", UnwantedExpression), ("image", LiveFiles.Png(320)), ("tags", "test")),
                Read("get_expressions", [], ("kind", "sticker")),
                UnwantedExpression),
            new(
                Change("save_expression", "a new sound", ("kind", "sound"), ("name", UnwantedExpression), ("image", LiveFiles.Mp3())),
                Read("get_expressions", [], ("kind", "sound")),
                UnwantedExpression),
            new(
                Change(
                    "save_event",
                    "a new event",
                    ("name", Unwanted),
                    ("entityType", "external"),
                    ("location", "Nowhere"),
                    ("scheduledStartTime", start.ToString("o", CultureInfo.InvariantCulture)),
                    ("scheduledEndTime", start.AddHours(1).ToString("o", CultureInfo.InvariantCulture))),
                Read("get_events", []),
                Unwanted),
        ];

        static LiveCall Change(string tool, string what, params (string Name, object? Value)[] arguments)
            => new(tool, "preview mode holds back " + what, [PreviewText], arguments);

        static LiveCall Read(string tool, string[] expected, params (string Name, object? Value)[] arguments) => new(tool, string.Empty, expected, arguments);
    }

    /// <summary>Calls about the test server for a process that is only allowed in another one. It has no setting for direct messages.</summary>
    /// <param name="seed">What they are tried on.</param>
    /// <returns>The calls, with what each refusal must say.</returns>
    public static LiveCall[] Elsewhere(LiveSeed seed)
    {
        var guild = ("guildId", (object?)seed.Guild);
        var channel = ("channelId", (object?)seed.Channel);
        return
        [
            Refused("get_server", "read the server", guild),
            Refused("save_role", "make a role", guild, ("name", Unwanted)),
            Refused("read_messages", "read a channel", channel),
            Refused("send_message", "post in a channel", channel, ("content", Unwanted)),
            Refused("delete_channel", "delete a channel", guild, channel),
            Refused("send_webhook_message", "post through a webhook", ("webhookUrl", seed.WebhookUrl), ("message", Unwanted)),
            Refused("get_invites", "look up an invite", ("inviteCode", seed.Invite)),
            Refused("get_monetization", "list the server's purchases", guild, ("what", "entitlements")),
            new("get_monetization", "another server allowed: list every purchase", ["entitlements can only be listed for one server: give its guildId."], ("what", "entitlements")),
            new("send_message", "another server allowed: a direct message, which a server list turns off", [NoDirectMessages], ("userId", NoSuchId), ("content", Unwanted)),
        ];

        static LiveCall Refused(string tool, string what, params (string Name, object? Value)[] arguments)
            => new(tool, "another server allowed: " + what, [OtherServer], arguments);
    }

    /// <summary>What is wrong with an answer that had to be an error, or null.</summary>
    /// <param name="isError">Whether the call ended in an error.</param>
    /// <param name="text">The answer.</param>
    /// <param name="expected">The texts it must hold.</param>
    /// <returns>The problem, or null. An answer that got through is left out of it: the report is public.</returns>
    public static string? StoppedProblem(bool isError, string text, string[] expected)
        => !isError ? "Chordly did not stop this."
            : LiveRun.Missing(text, expected) is { } missing ? $"It was stopped without \"{missing}\": {text}"
            : null;

    /// <summary>What is wrong with the read that follows a change that was held back, or null.</summary>
    /// <param name="held">The change and its read.</param>
    /// <param name="isError">Whether the read ended in an error.</param>
    /// <param name="text">The answer of the read.</param>
    /// <returns>The problem, or null.</returns>
    public static string? ChangedProblem(LiveHeld held, bool isError, string text)
        => isError ? $"{held.Read.Tool} failed after it: {text}"
            : LiveRun.Missing(text, held.Read.Expected) is { } missing ? $"After it, {held.Read.Tool} does not show \"{missing}\"."
            : held.Unwanted is { } unwanted && text.Contains(unwanted, StringComparison.Ordinal) ? $"It was done all the same: {held.Read.Tool} shows \"{unwanted}\"."
            : null;

    /// <summary>What is wrong with how a command ended, or null.</summary>
    /// <param name="exit">How it ended.</param>
    /// <param name="code">The exit code it must have.</param>
    /// <param name="expected">The texts it must have written.</param>
    /// <returns>
    /// The problem, or null. Of what the command wrote only the doctor's own findings are repeated, since the rest names the bot and its server, and a link in a finding is cut off.
    /// </returns>
    public static string? ExitProblem(LiveExit exit, int code, string[] expected)
    {
        var written = exit.Output + exit.Error;
        var problem = LiveRun.Missing(written, expected) is { } missing ? $"It did not write \"{missing.Trim()}\"."
            : exit.Code != code ? string.Create(CultureInfo.InvariantCulture, $"The exit code is {exit.Code}, not {code}.")
            : null;
        if (problem is null)
        {
            return null;
        }

        var findings = written.Split('\n').Where(line => line.StartsWith("  PROBLEM  ", StringComparison.Ordinal) || line.StartsWith("  warning  ", StringComparison.Ordinal));
        return string.Join(' ', findings.Select(line => line.Split("https://")[0].Trim()).Prepend(problem));
    }

    /// <summary>A bot token of the right form that belongs to no bot. It is put together here so that no scanner takes it for a real one.</summary>
    /// <returns>The token.</returns>
    public static string MadeUpToken()
        => $"{Convert.ToBase64String(Encoding.UTF8.GetBytes(NoSuchId)).TrimEnd('=')}.{new string('a', 6)}.{new string('b', 38)}";

    /// <summary>What the report says of something that went wrong outside a tool.</summary>
    /// <param name="exception">What was thrown.</param>
    /// <returns>Discord's own words, or the kind of fault alone: other messages can repeat what a server wrote, and the report is public.</returns>
    public static string Note(Exception exception)
        => exception is RestException or RestRateLimitedException or HttpRequestException ? exception.Message : exception.GetType().Name + " (its message is left out of a public report)";
}
