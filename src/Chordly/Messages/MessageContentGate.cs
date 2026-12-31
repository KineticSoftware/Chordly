using NetCord.Rest;
using NetCord;

namespace Chordly.Messages;

/// <summary>
/// Tells the message tools when Discord is hiding message text. Without the Message Content intent, REST returns an empty
/// <c>content</c>, no embeds and no attachments for other people's messages (verified live, see FINDINGS F-016), which would
/// otherwise make <c>read_messages</c> look empty and <c>search_messages</c> report no matches.
/// </summary>
/// <remarks>The state comes from the application's own flags and is cached for a few minutes. If it cannot be read, nothing is said.</remarks>
public sealed class MessageContentGate(RestClient rest)
{
    internal const string Notice =
        "Note: the Message Content intent is switched off for this bot, so Discord hides the text, embeds, polls and attachments of other people's messages " +
        "(the bot's own messages, direct messages and messages that mention the bot are not affected). Results here may look empty or incomplete. " +
        "Enable \"Message Content Intent\" on the Bot page of the Discord Developer Portal.";

    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(30);

    private DateTime _checkedAtUtc = DateTime.MinValue;
    private bool _enabled = true;

    /// <summary>Returns the notice to append to a result, or <see langword="null"/> when content is visible or the state is unknown.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The notice, or null when message content is available.</returns>
    public async Task<string?> NoticeAsync(CancellationToken cancellationToken)
        => await IsEnabledAsync(cancellationToken) ? null : Notice;

    /// <summary>Appends the notice (on its own paragraph) when content is hidden.</summary>
    /// <param name="text">The tool's answer.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The text, followed by the notice when content is hidden.</returns>
    public async Task<string> WithNoticeAsync(string text, CancellationToken cancellationToken)
        => await NoticeAsync(cancellationToken) is { } notice ? $"{text}\n\n{notice}" : text;

    /// <summary>Whether the bot may read message content, asked from Discord and remembered for a while; a failed check counts as yes and is retried later.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>True when content is available or unknown.</returns>
    private async Task<bool> IsEnabledAsync(CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow - _checkedAtUtc < CacheFor)
        {
            return _enabled;
        }

        try
        {
            var application = await rest.GetCurrentApplicationAsync(cancellationToken: cancellationToken);
            const ApplicationFlags content = ApplicationFlags.GatewayMessageContent | ApplicationFlags.GatewayMessageContentLimited;
            _enabled = application.Flags is not { } flags || (flags & content) != 0;
            _checkedAtUtc = DateTime.UtcNow;
            return _enabled;
        }
        catch (RestException)
        {
            // Unknown: say nothing, but do not ask Discord again on every message tool call while it keeps failing.
            _enabled = true;
            _checkedAtUtc = DateTime.UtcNow - CacheFor + RetryAfterFailure;
            return true;
        }
    }
}
