using System.Text;

namespace Chordly.Common;

/// <summary>
/// The server's reusable <see cref="StringBuilder"/>s, for text that is built and turned into a string (every list tool). Their
/// buffers are kept for later calls, so a call allocates only the final string. After a builder has grown, its next use joins the
/// pieces into one buffer, once.
/// </summary>
internal static class StringBuilders
{
    // Text is built without waiting for anything, so only a few are in use at once, however many clients call. The exception is the
    // channel search, which holds one from its first match to its end; with more of those at once than this, the others make their own.
    private const int MaxKept = 8;

    // Room for long answers, such as a channel search through 1,000 messages of usual length. At two bytes a character the
    // builders keep at most 8 MB together. A builder that grows above this is dropped, and a later call makes a new one.
    private const int MaxKeptCapacity = 512 * 1024;

    private static readonly StringBuilderPool s_pool = new(MaxKept, MaxKeptCapacity);

    /// <summary>Takes a kept builder (emptied) or makes a new one.</summary>
    /// <returns>An empty builder; give it back with <see cref="ToStringAndReturn(StringBuilder)"/>.</returns>
    public static StringBuilder Rent() => s_pool.Rent();

    /// <summary>
    /// Builds the text and keeps the builder for a later use. Do not touch the builder afterwards, and do not give it back twice:
    /// another call may already be writing to it.
    /// </summary>
    /// <param name="sb">The builder from <see cref="Rent"/>.</param>
    /// <returns>The text.</returns>
    public static string ToStringAndReturn(StringBuilder sb) => s_pool.ToStringAndReturn(sb);

    /// <summary>Like <see cref="ToStringAndReturn(StringBuilder)"/>, for a text whose first line is known only at the end.</summary>
    /// <param name="sb">The builder from <see cref="Rent"/>.</param>
    /// <param name="before">What comes before the builder's text.</param>
    /// <returns>Both as one text.</returns>
    public static string ToStringAndReturn(StringBuilder sb, string before) => s_pool.ToStringAndReturn(sb, before);

    /// <summary>Keeps the builder for a later use without building its text, for work that failed. Do not touch it afterwards.</summary>
    /// <param name="sb">The builder from <see cref="Rent"/>.</param>
    public static void Return(StringBuilder sb) => s_pool.Return(sb);
}
