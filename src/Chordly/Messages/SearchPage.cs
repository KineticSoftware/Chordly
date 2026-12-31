using System.Runtime.InteropServices;
using System.Text.Json;
using Chordly.Common;

namespace Chordly.Messages;

/// <summary>
/// The hits of one search. They are read in place from Discord's answers, which are kept in pooled memory until this is disposed.
/// </summary>
/// <param name="wanted">How many hits are looked for.</param>
internal sealed class SearchPage(int wanted) : IDisposable
{
    private readonly List<PooledJson> _answers = [];

    /// <summary>The messages, as Discord sent them.</summary>
    public List<JsonElement> Messages { get; } = new(wanted);

    /// <summary>
    /// How many messages match in all, when Discord said: the highest number of all answers. While Discord indexes new messages, one
    /// answer can know fewer of them than the one before, and going by that would end the search too early.
    /// </summary>
    public int? Total { get; private set; }

    /// <summary>True when Discord has no index for the server yet.</summary>
    public bool Indexing { get; private set; }

    /// <summary>
    /// Takes over one answer and adds its hits, up to the number wanted. A hit of an earlier answer is passed over: when an answer leaves
    /// out newer messages, the others move up, and the next page repeats some of them.
    /// </summary>
    /// <param name="answer">Discord's answer, which this disposes from now on, or null when it had no body.</param>
    /// <returns>How many groups of hits the answer had, or 0 when there is nothing more to ask for.</returns>
    public int Add(PooledJson? answer)
    {
        JsonElement groups = default;
        if (answer is not null)
        {
            _answers.Add(answer);
            groups = answer.Root.Field("messages"u8);
        }

        if (groups.ValueKind != JsonValueKind.Array)
        {
            // Discord answers "index not yet available" (code 110000) while it builds the search index for a server.
            Indexing = Messages.Count == 0;
            return 0;
        }

        if (answer!.Root.Field("total_results"u8) is var total && total.HasValue())
        {
            Total = Math.Max(Total ?? 0, total.GetInt32());
        }

        var earlier = Messages.Count;
        foreach (var group in groups.EnumerateArray())
        {
            if (!group.HasValue())
            {
                continue;
            }

            foreach (var message in group.EnumerateArray())
            {
                if (message.HasValue() && Messages.Count < wanted && !IsAmongFirst(earlier, message))
                {
                    Messages.Add(message);
                }
            }
        }

        return groups.GetArrayLength();
    }

    /// <summary>Whether a message is one of the first ones here.</summary>
    /// <param name="count">How many of them to look at.</param>
    /// <param name="message">The message.</param>
    /// <returns>True when one of them has the same ID.</returns>
    private bool IsAmongFirst(int count, JsonElement message)
    {
        if (count == 0 || message.Field("id"u8) is var id && !id.HasValue())
        {
            return false;
        }

        var raw = JsonMarshal.GetRawUtf8Value(id);
        for (var i = 0; i < count; i++)
        {
            if (Messages[i].Field("id"u8) is var other && other.HasValue() && JsonMarshal.GetRawUtf8Value(other).SequenceEqual(raw))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gives the memory of the answers back; the messages cannot be read after this.</summary>
    public void Dispose()
    {
        foreach (var answer in _answers)
        {
            answer.Dispose();
        }
    }
}
