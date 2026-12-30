using Chordly.Common;
using NetCord;
using NetCord.Rest;

namespace Chordly.Messages;

/// <summary>Reads the pinned messages of a channel, which Discord gives in pages of 50.</summary>
internal static class PinReader
{
    private const int PageSize = 50;

    /// <summary>
    /// Reads the latest pins. NetCord asks for the next page with a time cut to whole seconds, and so misses the pins from the second
    /// a page ends in (finding F-060). Here each page starts a second late instead, and what was read before is left out.
    /// </summary>
    /// <param name="rest">The Discord REST client.</param>
    /// <param name="channel">ID of the channel.</param>
    /// <param name="count">The most pins to read.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The pins, the latest first.</returns>
    public static async Task<List<MessagePin>> ReadAsync(RestClient rest, ChannelId channel, int count, CancellationToken cancellationToken)
    {
        List<MessagePin> pins = [];
        PaginationProperties<DateTimeOffset>? next = null;
        while (true)
        {
            var (read, known) = (0, pins.Count);
            // NetCord heeds the token only when the enumeration gets it too.
            await foreach (var pin in rest.GetChannelPinsAsync(channel.Value, next, cancellationToken: cancellationToken).WithCancellation(cancellationToken))
            {
                if (!IsAmong(pins, known, pin.Message.Id))
                {
                    pins.Add(pin);
                }

                if (++read == PageSize || pins.Count == count)
                {
                    break; // before NetCord asks for the next page itself
                }
            }

            if (read < PageSize || pins.Count == count)
            {
                return pins;
            }

            // A page with nothing new is a second with more than 50 pins. Discord gives no way to the rest of them, so go on before it.
            var last = pins[^1].PinnedAt;
            next = new PaginationProperties<DateTimeOffset> { From = pins.Count == known ? last : last.AddSeconds(1) };
        }
    }

    /// <summary>Whether a message is one of the first pins of the list. Looks from the end, where one that comes twice is.</summary>
    /// <param name="pins">The pins so far.</param>
    /// <param name="first">How many of them to look at.</param>
    /// <param name="message">ID of the message.</param>
    /// <returns>True when it is there already.</returns>
    private static bool IsAmong(List<MessagePin> pins, int first, ulong message)
    {
        for (var i = first - 1; i >= 0; i--)
        {
            if (pins[i].Message.Id == message)
            {
                return true;
            }
        }

        return false;
    }
}
