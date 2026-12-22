using NetCord;

namespace Chordly.Messages;

/// <summary>Choices made when sending a message, shared by the message and webhook tools.</summary>
internal static class SendOptions
{
    /// <summary>The flags of a message being sent: no link previews and no notification.</summary>
    /// <param name="suppressEmbeds">true to hide link previews.</param>
    /// <param name="silent">true to send without notifying anyone.</param>
    /// <returns>The flags, or null when neither was asked for.</returns>
    public static MessageFlags? Flags(bool? suppressEmbeds, bool? silent)
    {
        var flags = (suppressEmbeds == true ? MessageFlags.SuppressEmbeds : 0) | (silent == true ? MessageFlags.SuppressNotifications : 0);
        return flags == 0 ? null : flags;
    }
}
