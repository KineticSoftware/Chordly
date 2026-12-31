using NetCord;
using NetCord.Rest;

namespace Chordly.Tests.Live;

/// <summary>
/// A forwarded message for the live run to read back. No tool forwards a message or sends a file, so the test bot posts both
/// through the API itself.
/// </summary>
internal static class LiveForward
{
    /// <summary>The text of the message that is forwarded.</summary>
    public const string Text = "chordly live test, to be forwarded";

    /// <summary>The title of its embed.</summary>
    public const string Title = "Forwarded embed";

    /// <summary>The name of its file.</summary>
    public const string FileName = "chordly-forwarded.txt";

    /// <summary>
    /// What a read of the forward must show. The forward itself has no text, file or embed, so each of these can only come from what
    /// it forwards.
    /// </summary>
    public static readonly string[] Shown =
        ["Forwarded message (original author unknown): ", Text, "(Attachment ID: ", "`" + FileName + "`", "Embed: `" + Title + "`"];

    /// <summary>Posts a message with text, an embed and a file in one channel, and forwards it to another.</summary>
    /// <param name="bot">The test bot of the run.</param>
    /// <param name="from">ID of the channel the message is posted in.</param>
    /// <param name="to">ID of the channel it is forwarded to.</param>
    /// <returns>ID of the forward.</returns>
    public static async Task<string> PostAsync(LiveTestBot bot, string from, string to)
    {
        var source = ulong.Parse(from, System.Globalization.CultureInfo.InvariantCulture);
        var target = ulong.Parse(to, System.Globalization.CultureInfo.InvariantCulture);
        var cancellationToken = LiveStop.Token;
        using var rest = bot.CreateClient();
        using var file = new MemoryStream("chordly live test"u8.ToArray());
        var message = await rest.SendMessageAsync(source, Source(file), cancellationToken: cancellationToken);
        var forward = await rest.SendMessageAsync(target, ForwardOf(source, message.Id), cancellationToken: cancellationToken);
        return forward.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The message that is forwarded.</summary>
    /// <param name="file">The content of its file.</param>
    /// <returns>What to send.</returns>
    internal static MessageProperties Source(Stream file) => new()
    {
        Content = Text,
        Embeds = [new EmbedProperties { Title = Title, Description = "An embed that is forwarded" }],
        Attachments = [new AttachmentProperties(FileName, file)],
    };

    /// <summary>A forward of a message, which holds nothing of its own.</summary>
    /// <param name="channel">ID of the channel the message is in.</param>
    /// <param name="message">ID of the message.</param>
    /// <returns>What to send.</returns>
    internal static MessageProperties ForwardOf(ulong channel, ulong message) => new()
    {
        MessageReference = MessageReferenceProperties.Forward(channel, message),
    };
}
