using Chordly.Hosting.Logging;
using ModelContextProtocol.Protocol;

namespace Chordly.Presence;

/// <summary>What the bot is doing, as far as its status is concerned.</summary>
internal enum ActivityKind
{
    Idle,
    Read,
    Write,
    Destructive,
}

/// <summary>The little custom statuses the bot shows: cute, and never the name of the tool in use.</summary>
internal static class PresenceMood
{
    private static readonly string[] Idle =
    [
        "mrrp… waiting for headpats :3",
        "curled up and purring softly ~",
        "staring at a wall like a cat :3",
        "mrrp? anybody there? 👀",
        "loafing in a sunbeam ☀️ mrrp",
        "tail swishing, doing absolutely nothing :3",
        "nya… is it snack time yet? 🐟",
        "kneading a blanket with tiny paws ~",
        "waiting for someone to say hi :3",
        "napping with one eye open 😸",
        "blinking slowly at you… mrrp 💕",
        "pretending not to wait for pets :3",
    ];

    private static readonly string[] Read =
    [
        "sniffing through the chat, nya~ 👀",
        "reading very carefully… mrrp :3",
        "peeking at messages with big eyes ✨",
        "ears perked, catching up on the chat :3",
        "scrolling with a curious paw 🐾",
        "squinting at tiny words… nya?",
        "whiskers twitching at the gossip 👀",
        "reading every word, mrrp~ 📖",
        "tilting head at some very interesting words :3",
        "wiggling my butt before pouncing on the next message 🐾",
        "purring over a very long scroll… mrrp~",
        "peeking over the top of the chat like a loaf 👀",
    ];

    private static readonly string[] Write =
    [
        "typing with tiny paws ✍️ nya~",
        "scribbling something cute :3",
        "mrrp… writing it all down ✨",
        "tippy-tapping on the keyboard 💕",
        "carefully pressing keys with toe beans 🐾",
        "making little changes, mrrp~ ✨",
        "arranging things just so :3",
        "tidying up with soft paws 🧶",
        "leaving a tiny paw print, nya~ 🐾",
        "mrrp… putting everything in its cozy place 🧺",
        "tapping out a tiny masterpiece, nya~ ✨",
        "stitching it together with yarn and paws 🧶",
    ];

    private static readonly string[] Destructive =
    [
        "claws out… careful paws 😼",
        "pawing at something fragile… mrrp 🫣",
        "knocking things off the shelf, as cats do 😼",
        "sharpening claws on something… 😾",
        "holding my breath, one paw hovering 🫣",
        "this might go bonk… nya 😿",
        "swatting at a thing that must go 😼",
        "very serious cat business, mrrp… 🔪",
        "gently nudging it off the table… 😼",
        "eyes wide, tail puffed… here goes 🙀",
        "squeezing through a very small gap, mrrp… 😿",
        "pushing the glass to the edge… slowly… 😼",
    ];

    /// <summary>A phrase for <paramref name="kind"/>, different on each call.</summary>
    /// <param name="kind">The kind of activity to describe.</param>
    /// <returns>One phrase, chosen at random.</returns>
    public static string Pick(ActivityKind kind)
    {
        var pool = Pool(kind);
        return pool[Random.Shared.Next(pool.Length)];
    }

    /// <summary>read, write or destructive, from a tool's annotations; the same classes as the call log.</summary>
    /// <param name="annotations">The tool's annotations, or null.</param>
    /// <returns>The kind.</returns>
    public static ActivityKind KindOf(ToolAnnotations? annotations) => ToolCallLog.KindOf(annotations) switch
    {
        "read" => ActivityKind.Read,
        "DESTRUCTIVE" => ActivityKind.Destructive,
        _ => ActivityKind.Write,
    };

    /// <summary>The phrases of a kind.</summary>
    /// <param name="kind">The kind of activity.</param>
    /// <returns>The phrases.</returns>
    internal static string[] Pool(ActivityKind kind) => kind switch
    {
        ActivityKind.Read => Read,
        ActivityKind.Write => Write,
        ActivityKind.Destructive => Destructive,
        _ => Idle,
    };
}
