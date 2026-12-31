using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord;

namespace Chordly.Messages;

/// <summary>
/// The poll of a message: its question, when it ends, and each answer after its ID, which is what <c>get_poll_voters</c> takes, with its
/// votes. A message with a poll has no text of its own. The question and the answers are as untrusted as a message's text and are written as
/// code. Discord keeps them short (300 and 55 characters, 10 answers), so nothing is cut.
/// </summary>
internal static class PollText
{
    /// <summary>Stands in for the name of a custom emoji that Discord did not send, as in <see cref="ReactionText"/>.</summary>
    private const string NoName = "unknown";

    /// <summary>Adds the poll of a message.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="poll">The poll; null adds nothing.</param>
    public static void Append(StringBuilder sb, MessagePoll? poll)
    {
        if (poll is null)
        {
            return;
        }

        var results = poll.Results;
        AppendStart(sb, poll.Question.Text, poll.ExpiresAt, poll.AllowMultiselect, results is not null, results?.IsFinalized == true);
        var answers = poll.Answers;
        for (var i = 0; i < answers.Count; i++) // index loops: foreach over an interface boxes an enumerator
        {
            var answer = answers[i];
            sb.Append("\n    ").Append(answer.AnswerId).Append(". ");
            if (answer.PollMedia.Emoji is { } emoji)
            {
                MessageFormatter.AppendName(sb, emoji.Name ?? NoName);
                if (emoji.Id is { } id)
                {
                    sb.Append(':').Append(id);
                }

                sb.Append(' ');
            }

            AppendAnswer(sb, answer.PollMedia.Text);
            if (results is not null)
            {
                AppendVotes(sb, Votes(results.Answers, answer.AnswerId));
            }
        }
    }

    /// <summary>Adds the poll of a message from Discord's JSON.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="poll">The message's poll; anything but an object adds nothing.</param>
    /// <param name="buffer">Room for any text of the message.</param>
    public static void AppendJson(StringBuilder sb, JsonElement poll, Span<char> buffer)
    {
        if (poll.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var results = poll.Field("results"u8);
        var hasResults = results.HasValue();
        var expiry = poll.Field("expiry"u8);
        AppendStart(
            sb, Text(poll.Field("question"u8).Field("text"u8), buffer), expiry.HasValue() && expiry.TryGetDateTimeOffset(out var ends) ? ends : null,
            poll.Field("allow_multiselect"u8).ValueKind == JsonValueKind.True, hasResults, results.Field("is_finalized"u8).ValueKind == JsonValueKind.True);

        var answers = poll.Field("answers"u8);
        if (answers.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var counts = results.Field("answer_counts"u8);
        foreach (var answer in answers.EnumerateArray())
        {
            var answerId = Number(answer.Field("answer_id"u8));
            var media = answer.Field("poll_media"u8);
            sb.Append("\n    ").Append(answerId).Append(". ");
            if (media.Field("emoji"u8) is var emoji && emoji.HasValue())
            {
                MessageFormatter.AppendName(sb, emoji.Field("name"u8).TryGetText(buffer, out var name) ? name : NoName);
                if (emoji.Field("id"u8).TryGetText(buffer, out var id))
                {
                    sb.Append(':').Append(id);
                }

                sb.Append(' ');
            }

            AppendAnswer(sb, Text(media.Field("text"u8), buffer));
            if (hasResults)
            {
                AppendVotes(sb, Votes(counts, answerId));
            }
        }
    }

    /// <summary>Whether the question or an answer of a poll has a text, ignoring case.</summary>
    /// <param name="poll">The message's poll from Discord's JSON; anything but an object has none.</param>
    /// <param name="wanted">The text to look for.</param>
    /// <returns>True when one has it.</returns>
    public static bool Contains(JsonElement poll, string wanted)
    {
        if (poll.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (poll.Field("question"u8).Field("text"u8).ContainsText(wanted))
        {
            return true;
        }

        var answers = poll.Field("answers"u8);
        if (answers.ValueKind == JsonValueKind.Array)
        {
            foreach (var answer in answers.EnumerateArray())
            {
                if (answer.Field("poll_media"u8).Field("text"u8).ContainsText(wanted))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Adds the first line: the question, when the poll ends and how it is voted on. After the end Discord takes a while to count the votes
    /// for good, and the line says so until then.
    /// </summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="question">The question.</param>
    /// <param name="ends">When it ends or ended, or null when Discord gives no time.</param>
    /// <param name="several">Whether a person can choose more than one answer.</param>
    /// <param name="hasResults">Whether Discord sent the votes. It may leave them out, which does not mean that there are none.</param>
    /// <param name="isFinal">Whether the poll is over and its votes are counted for good.</param>
    private static void AppendStart(StringBuilder sb, ReadOnlySpan<char> question, DateTimeOffset? ends, bool several, bool hasResults, bool isFinal)
    {
        sb.Append("\n  Poll: ");
        AppendAnswer(sb, question);
        var isOver = isFinal || ends <= DateTimeOffset.UtcNow;
        sb.Append(isOver ? " (ended" : ends is null ? " (no end" : " (ends");
        if (ends is { } time)
        {
            sb.Append(' ');
            MessageFormatter.AppendTimestamp(sb, time);
        }

        sb.Append(several ? ", several answers allowed" : ", one answer each").Append(
            isFinal ? ", final votes)" : !hasResults ? ", votes unknown)" : isOver ? ", votes not final yet)" : ")");
    }

    /// <summary>Adds the text of a question or an answer as code, or nothing when Discord sent none.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="text">The text.</param>
    private static void AppendAnswer(StringBuilder sb, ReadOnlySpan<char> text)
    {
        if (!text.IsEmpty)
        {
            MessageFormatter.AppendCode(sb, text);
        }
    }

    /// <summary>Adds how many votes an answer has.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="votes">How many.</param>
    private static void AppendVotes(StringBuilder sb, int votes) => sb.Append(": ").Append(votes).Append(votes == 1 ? " vote" : " votes");

    /// <summary>The votes for an answer. Discord leaves out the answers nobody chose.</summary>
    /// <param name="counts">The counts Discord sent.</param>
    /// <param name="answerId">ID of the answer.</param>
    /// <returns>How many, 0 when the answer is not among them.</returns>
    private static int Votes(IReadOnlyList<MessagePollAnswerCount> counts, int answerId)
    {
        for (var i = 0; i < counts.Count; i++)
        {
            if (counts[i].AnswerId == answerId)
            {
                return counts[i].Count;
            }
        }

        return 0;
    }

    /// <summary>The votes for an answer from Discord's JSON, which leaves out the answers nobody chose.</summary>
    /// <param name="counts">The counts Discord sent.</param>
    /// <param name="answerId">ID of the answer.</param>
    /// <returns>How many, 0 when the answer is not among them.</returns>
    private static int Votes(JsonElement counts, int answerId)
    {
        if (counts.ValueKind == JsonValueKind.Array)
        {
            foreach (var count in counts.EnumerateArray())
            {
                if (Number(count.Field("id"u8)) == answerId)
                {
                    return Number(count.Field("count"u8));
                }
            }
        }

        return 0;
    }

    /// <summary>A number of the JSON.</summary>
    /// <param name="element">The field.</param>
    /// <returns>The number, 0 when it is missing or null.</returns>
    private static int Number(JsonElement element) => element.HasValue() ? element.GetInt32() : 0;

    /// <summary>The text of a JSON string.</summary>
    /// <param name="element">The string, or a missing field or <c>null</c>, which has no text.</param>
    /// <param name="buffer">Where the text is written; it holds until the next text is written there.</param>
    /// <returns>The text.</returns>
    private static ReadOnlySpan<char> Text(JsonElement element, Span<char> buffer) => element.TryGetText(buffer, out var text) ? text : default;
}
