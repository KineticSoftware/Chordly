using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// What the live run sends to check the message tools with, and how it reads the messages in an answer. No tool sends a file, so the
/// messages with one are made here for the test bot to post through the API itself.
/// </summary>
internal static partial class LiveMessages
{
    /// <summary>A picture on Discord's own servers, which an embed or a link can point to.</summary>
    public const string PictureUrl = "https://cdn.discordapp.com/embed/avatars/0.png";

    /// <summary>The colour of <see cref="FullEmbed"/>.</summary>
    public const int EmbedColor = 0x5865F2;

    /// <summary>The end of <see cref="LongText"/>, which only a read of the one message shows.</summary>
    public const string LongEnd = "end of the long embed";

    /// <summary>An embed text that a list cuts.</summary>
    public static readonly string LongText = string.Concat(Enumerable.Repeat("filling ", 60)) + LongEnd;

    /// <summary>An embed with every part <c>send_message</c> takes.</summary>
    public static readonly object FullEmbed = new
    {
        title = "Every part",
        description = "The text of the embed",
        url = "https://example.com/chordly",
        color = EmbedColor,
        footer = "The footer",
        imageUrl = PictureUrl,
        thumbnailUrl = "https://cdn.discordapp.com/embed/avatars/1.png",
        fields = new[] { new { name = "First", value = "one", inline = true }, new { name = "Second", value = "two", inline = false } },
    };

    /// <summary>What a read of one message shows of <see cref="FullEmbed"/>. The colour is not shown.</summary>
    public static readonly string[] FullEmbedShown =
    [
        "Embed: `Every part`", "URL: https://example.com/chordly", "Description: `The text of the embed`", "Field `First`: `one`", "Field `Second`: `two`",
        "Footer: `The footer`", "Image: " + PictureUrl, "Thumbnail: https://cdn.discordapp.com/embed/avatars/1.png",
    ];


    // What the tools write, in the words the run looks for. LiveMessagesTests gets each of them from the tools themselves.

    /// <summary>What every read says while Discord hides other people's messages.</summary>
    public const string ContentHidden = "the Message Content intent is switched off for this bot";

    /// <summary>What a list of voters says when it is empty.</summary>
    public const string NobodyVoted = "Nobody voted for that answer.";

    /// <summary>What a list of super reactions says when it is empty.</summary>
    public const string NoSuperReaction = "Nobody reacted with 👍 as a super reaction.";

    /// <summary>What a channel with no pins says.</summary>
    public const string NoPins = "No pinned messages.";

    /// <summary>What a search for two messages says when there are more.</summary>
    public const string TwoOfMore = "**Found 2 messages (Discord counts ";

    /// <summary>What a channel that follows another twice has.</summary>
    public const string TwoWebhooks = "**Retrieved 2 webhooks:**";

    /// <summary>What following a channel answers.</summary>
    public const string Followed = "(webhook ID: ";

    /// <summary>What a read of one message with a file, or a list with it, shows of the 17-byte text file.</summary>
    public const string ReadFile = "`chordly-read.txt` (17 B, text/plain";

    /// <summary>What a list writes before a message that is a reply.</summary>
    public static string ReplyTo(string message) => $"[Reply to: {message}]";

    /// <summary>The start of the answer when nobody replied to a message.</summary>
    public static string NoReplies(string message) => "No replies to message " + message;

    /// <summary>The answer of a channel search that finds nothing.</summary>
    public static string NoMatch(string word, int scanned) => $"No messages containing '{word}' in the {scanned} most recent messages.";

    /// <summary>The start of the answer of a channel search that finds one message.</summary>
    public const string OneMatch = "**Found 1 matching messages (scanned ";

    /// <summary>The start of the answer with a channel's pins.</summary>
    public static string Pinned(int count) => $"**{count} pinned messages:**";

    /// <summary>The end of a line of the audit log.</summary>
    public static string Reason(string reason) => "| reason: " + reason;
    /// <summary>
    /// A word nobody has written before, so that a search finds this run's messages and not those of an earlier one that are still in
    /// Discord's index. It has letters only, because a search may take digits and letters for two words.
    /// </summary>
    /// <returns>The word.</returns>
    public static string NewWord() => "q" + RandomNumberGenerator.GetString("bcdfghjklmnpqrtvwxz", 14);

    /// <summary>The ID a message would have that was sent at some time. Nothing has it.</summary>
    /// <param name="time">The time.</param>
    /// <returns>The ID.</returns>
    public static string IdAt(DateTimeOffset time)
        => ((ulong)(time.ToUnixTimeMilliseconds() - 1420070400000) << 22).ToString(CultureInfo.InvariantCulture);

    /// <summary>A message with a file and, when a title is given, an embed.</summary>
    /// <param name="content">Its text.</param>
    /// <param name="fileName">The name of its file.</param>
    /// <param name="file">The content of its file.</param>
    /// <param name="title">The title of its embed, or null for no embed.</param>
    /// <param name="description">The text of its embed.</param>
    /// <returns>What to send.</returns>
    public static MessageProperties WithFile(string content, string fileName, Stream file, string? title = null, string? description = null) => new()
    {
        Content = content,
        Attachments = [new AttachmentProperties(fileName, file)],
        Embeds = title is null ? null : [new EmbedProperties { Title = title, Description = description }],
    };

    /// <summary>A webhook message that pings @everyone and a role, which no tool sends. It is silent, so nobody is disturbed.</summary>
    /// <param name="content">Its text, which has the mentions in it.</param>
    /// <returns>What to send.</returns>
    public static WebhookMessageProperties Pinging(string content) => new()
    {
        Content = content,
        AllowedMentions = AllowedMentionsProperties.All,
        Flags = NetCord.MessageFlags.SuppressNotifications,
    };

    /// <summary>The bytes of a data URI, such as <see cref="LiveFiles"/> makes.</summary>
    /// <param name="dataUri">The data URI.</param>
    /// <returns>A stream of the bytes.</returns>
    public static MemoryStream Bytes(string dataUri) => new(Convert.FromBase64String(dataUri[(dataUri.IndexOf(',', StringComparison.Ordinal) + 1)..]));

    /// <summary>The IDs of the messages an answer lists, in its order.</summary>
    /// <param name="answer">The text of an answer.</param>
    /// <returns>The IDs.</returns>
    public static string[] Ids(string answer) => [.. Entry().Matches(answer).Select(match => match.Groups[1].Value)];

    /// <summary>What is wrong with an answer that must list some messages and leave out others.</summary>
    /// <param name="answer">The text of the answer.</param>
    /// <param name="wanted">IDs of the messages it must list.</param>
    /// <param name="unwanted">IDs of the messages it must not list.</param>
    /// <returns>What is wrong, or null.</returns>
    public static string? Problem(string answer, string[] wanted, string[] unwanted)
    {
        var ids = Ids(answer);
        var missing = wanted.Except(ids).ToArray();
        var extra = unwanted.Intersect(ids).ToArray();
        return missing.Length == 0 && extra.Length == 0 ? null
            : $"Of the {ids.Length} messages listed, missing: {Listed(missing)}; should not be there: {Listed(extra)}.";
    }

    /// <summary>What is wrong with an answer that must list exactly some messages in an order.</summary>
    /// <param name="answer">The text of the answer.</param>
    /// <param name="expected">The IDs in order.</param>
    /// <returns>What is wrong, or null.</returns>
    public static string? OrderProblem(string answer, string[] expected)
    {
        var ids = Ids(answer);
        return ids.SequenceEqual(expected) ? null : $"The messages should be {Listed(expected)} and are {Listed(ids)}.";
    }

    private static string Listed(string[] ids) => ids.Length == 0 ? "none" : string.Join(", ", ids);

    [GeneratedRegex(@"^- \(ID: (\d+)\) \*\*\[", RegexOptions.Multiline)]
    private static partial Regex Entry();
}
