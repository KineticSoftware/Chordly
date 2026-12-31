using System.Globalization;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// What a person did once on the test server, by hand, for the live run to read: a bot cannot vote, react as somebody else or be
/// interested in an event. docs/LIVE-TEST-FIXTURES.md says how to make them. The run only reads them.
/// </summary>
/// <param name="Channel">ID of the channel they are in.</param>
/// <param name="Message">ID of the person's message.</param>
/// <param name="Poll">ID of the message with the poll the person voted in.</param>
/// <param name="Person">ID of the person.</param>
internal sealed record LiveFixtures(string Channel, string Message, string Poll, string Person)
{
    public const string ChannelName = "live-fixtures";

    /// <summary>How the person's message starts.</summary>
    public const string MessageText = "Chordly fixture message, written by a person.";

    /// <summary>How the person's message that mentions @everyone starts. No bot can send one: the test bot lacks Mention Everyone, so that it cannot disturb people.</summary>
    public const string MentionText = "Chordly fixture mention:";

    /// <summary>The name of its file.</summary>
    public const string FileName = "chordly-fixture.txt";

    /// <summary>The host of its link.</summary>
    public const string LinkHost = "example.com";

    /// <summary>The person's reaction to it.</summary>
    public const string Reaction = "🎉";

    /// <summary>How the question of the poll starts.</summary>
    public const string PollText = "Chordly fixture poll";

    public const string EventName = "Chordly fixture event";

    /// <summary>Looks for the person's message and the poll in the channel.</summary>
    /// <param name="bot">The test bot of the run.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <returns>What was found, or null when one of them is not there.</returns>
    public static async Task<LiveFixtures?> FindAsync(LiveTestBot bot, string channel)
    {
        using var rest = bot.CreateClient();
        List<(ulong Id, ulong Author, bool IsBot, string Content, string? Poll)> messages = [];
        await foreach (var message in rest.GetMessagesAsync(ulong.Parse(channel, CultureInfo.InvariantCulture)).WithCancellation(LiveStop.Token))
        {
            messages.Add((message.Id, message.Author.Id, message.Author.IsBot, message.Content, message.Poll?.Question.Text));
        }

        return Pick(channel, messages);
    }

    /// <summary>Picks the person's message and the poll out of a channel's messages.</summary>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="messages">Its messages.</param>
    /// <returns>What was found, or null when one of them is not there.</returns>
    internal static LiveFixtures? Pick(string channel, IReadOnlyCollection<(ulong Id, ulong Author, bool IsBot, string Content, string? Poll)> messages)
    {
        var written = messages.FirstOrDefault(message => !message.IsBot && message.Content.StartsWith(MessageText, StringComparison.Ordinal));
        var poll = messages.FirstOrDefault(message => message.Poll?.StartsWith(PollText, StringComparison.Ordinal) == true);
        return written.Id == 0 || poll.Id == 0 ? null : new LiveFixtures(channel, Text(written.Id), Text(poll.Id), Text(written.Author));

        static string Text(ulong id) => id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>What an answer lacks, named without the person's own ID or name, because the report is public.</summary>
    /// <param name="answer">The text of the answer.</param>
    /// <param name="expected">The texts it must hold.</param>
    /// <returns>What is missing, or null.</returns>
    internal string? Missing(string answer, string[] expected)
        => LiveRun.Missing(answer, expected)?.Replace(Person, "(the person's ID)", StringComparison.Ordinal);
}
