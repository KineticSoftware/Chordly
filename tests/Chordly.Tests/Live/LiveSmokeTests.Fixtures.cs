namespace Chordly.Tests.Live;

public partial class LiveSmokeTests
{
    /// <summary>Reads what a person did once on the test server: a message, a reaction, a vote and interest in an event.</summary>
    /// <param name="run">The run.</param>
    /// <param name="bot">ID of the bot, which the person's message mentions.</param>
    private static async Task CoverFixturesAsync(LiveRun run, string bot)
    {
        var channel = IdIn(await run.QuietAsync("list_channels", ("nameContains", LiveFixtures.ChannelName)));
        var found = channel is null ? null : await LiveFixtures.FindAsync(run.Bot, channel);
        var happening = (await run.QuietAsync("get_events")).Split('\n').FirstOrDefault(line => line.Contains(LiveFixtures.EventName, StringComparison.Ordinal));
        if (found is null || IdIn(happening) is not { } eventId)
        {
            // They cannot be made by the run, so a developer's own server may lack them. The one the workflow uses may not.
            const string Why = "the things a person sets up by hand are not on the server; see docs/LIVE-TEST-FIXTURES.md";
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
            {
                run.Fail("get_poll_voters", "find what a person set up", Why);
            }
            else
            {
                run.Skip("get_poll_voters", Why);
            }

            return;
        }

        var person = $"(ID: {found.Person})";
        await HoldsAsync("get_poll_voters", "a person's vote", ["Retrieved 1 voters for answer 1", person], ("channelId", found.Channel), ("messageId", found.Poll), ("answerId", 1));
        await HoldsAsync("get_poll_voters", "an answer nobody chose", ["Nobody"], ("channelId", found.Channel), ("messageId", found.Poll), ("answerId", 2));
        string[] polled = [$"Poll: `{LiveFixtures.PollText}", "\n    1. `This one`: 1 vote\n", "\n    2. `Not this one`: 0 votes"];
        await HoldsAsync("read_messages", "the votes of a poll", polled, ("channelId", found.Channel), ("messageId", found.Poll));
        await HoldsAsync("read_messages", "the votes of a poll, in a list", polled, ("channelId", found.Channel));
        await HoldsAsync("search_messages", "a poll, by its question", polled, ("searchText", LiveFixtures.PollText), ("has", "poll"));
        await HoldsAsync("get_reactions", "a person's reaction", [person], ("channelId", found.Channel), ("messageId", found.Message), ("emoji", LiveFixtures.Reaction));
        await HoldsAsync("get_events", "who is interested", ["Retrieved 1 interested users", person], ("eventId", eventId), ("users", true));
        await HoldsAsync("get_events", "how many are interested", ["Interested: 1"], ("eventId", eventId), ("withUserCount", true));

        string[] written = [LiveFixtures.MessageText, $"(Author ID: {found.Person})", $"<@{bot}>", LiveFixtures.FileName, $"Reactions: {LiveFixtures.Reaction} 1"];
        await HoldsAsync("read_messages", "a person's message", written, ("channelId", found.Channel), ("messageId", found.Message));
        await HoldsAsync("read_messages", "a person's message, in a list", written, ("channelId", found.Channel));
        await HoldsAsync("search_messages", "a person's message, in its channel", ["Found 1 matching", LiveFixtures.MessageText], ("channelId", found.Channel), ("searchText", LiveFixtures.MessageText));

        // The index has long had this message, so each filter is asked once, and must find it.
        foreach (var (name, value) in new (string, object)[]
        {
            ("authorId", found.Person),
            ("authorType", "user"),
            ("mentions", bot),
            ("linkHostname", LiveFixtures.LinkHost),
            ("attachmentFilename", LiveFixtures.FileName),
            ("has", "file"),
        })
        {
            await HoldsAsync("search_messages", $"a person's message, by {name}", [$"(ID: {found.Message})"], ("searchText", "written by a person"), (name, value));
        }

        // Both of the person's messages have the word; only one mentions @everyone.
        await HoldsAsync("search_messages", "a person's message that mentions everyone", ["Found 1 messages", LiveFixtures.MentionText], ("searchText", "fixture"), ("mentionEveryone", true));
        await HoldsAsync("search_messages", "that mention everyone or not, because Discord ignores false", [LiveFixtures.MentionText, LiveFixtures.MessageText], ("searchText", "fixture"), ("mentionEveryone", false));
        await HoldsAsync("search_messages", "not from a person", ["No messages"], ("searchText", "written by a person"), ("authorType", "not_user"));

        // The answers name a person, so what is wrong is said without them.
        async Task HoldsAsync(string tool, string step, string[] expected, params (string Name, object? Value)[] arguments)
        {
            var missing = found.Missing(await run.QuietAsync(tool, arguments), expected);
            run.Check(tool, step, missing is null, $"The answer does not hold \"{missing}\". The answer is left out, because it can name a person.");
        }
    }
}
