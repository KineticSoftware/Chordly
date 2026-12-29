using System.Text;
using System.Text.Json;
using Chordly.Common;
using NetCord;

namespace Chordly.Messages;

/// <summary>
/// The reactions of a message on one line, such as <c>Reactions: 👍 3, party:750000000000000000 2</c>. An emoji is written the way
/// <c>get_reactions</c> and <c>add_reaction</c> take it.
/// </summary>
internal static class ReactionText
{
    /// <summary>Stands in for the name of a custom emoji that was deleted, which Discord no longer sends.</summary>
    private const string NoName = "unknown";

    /// <summary>Adds the reactions of a message.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="reactions">The reactions; an empty list adds nothing.</param>
    public static void Append(StringBuilder sb, IReadOnlyList<MessageReaction> reactions)
    {
        for (var i = 0; i < reactions.Count; i++) // an index loop: foreach over the interface boxes an enumerator
        {
            var reaction = reactions[i];
            AppendEmoji(sb, i == 0, reaction.Emoji.Name ?? NoName);
            if (reaction.Emoji.Id is { } id)
            {
                sb.Append(':').Append(id);
            }

            sb.Append(' ').Append(reaction.Count);
        }
    }

    /// <summary>Adds the reactions of a message from Discord's JSON.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="reactions">The message's reactions; anything but a list adds nothing.</param>
    /// <param name="buffer">Room for any text of the message.</param>
    public static void AppendJson(StringBuilder sb, JsonElement reactions, Span<char> buffer)
    {
        if (reactions.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var isFirst = true;
        foreach (var reaction in reactions.EnumerateArray())
        {
            var emoji = reaction.Field("emoji"u8);
            AppendEmoji(sb, isFirst, emoji.Field("name"u8).TryGetText(buffer, out var name) ? name : NoName);
            isFirst = false;
            if (emoji.Field("id"u8).TryGetText(buffer, out var id))
            {
                sb.Append(':').Append(id);
            }

            sb.Append(' ').Append(reaction.Field("count"u8) is var count && count.HasValue() ? count.GetInt32() : 0);
        }
    }

    /// <summary>Starts one reaction: the line before the first, a comma before the others, then the emoji's name.</summary>
    /// <param name="sb">The builder the text is added to.</param>
    /// <param name="isFirst">Whether it is the first reaction.</param>
    /// <param name="name">The emoji, or the name of a custom one.</param>
    private static void AppendEmoji(StringBuilder sb, bool isFirst, ReadOnlySpan<char> name)
    {
        sb.Append(isFirst ? "\n  Reactions: " : ", ");
        MessageFormatter.AppendName(sb, name);
    }
}
