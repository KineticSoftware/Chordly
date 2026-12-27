using System.Globalization;
using System.Text;

namespace Chordly.Benchmarks.Harness;

/// <summary>
/// The messages of the canned server's busiest channel, and the hits of a server-wide search. Hundreds of people wrote them; most
/// are short and some reach Discord's 2,000 characters. Some have embeds, files, mentions, a replied-to message or reactions.
/// </summary>
internal static class MessageFixtures
{
    /// <summary>How many messages the channel has.</summary>
    public const int InChannel = 100_000;

    /// <summary>How many messages of the server match a search, whatever is searched for.</summary>
    public const int SearchHits = 10_000;

    /// <summary>How many people write messages.</summary>
    public const int Authors = 300;

    /// <summary>The longest message Discord takes.</summary>
    public const int MaxLength = 2_000;

    /// <summary>The word the search scenarios look for: in about 1 message in 3 of the channel, and in every search hit.</summary>
    public const string Searched = "green";

    // About four minutes between one message and the next: an ID holds the milliseconds since 2015 above its lowest 22 bits.
    private const ulong Step = 1_000_000_000_000;

    private static readonly string[] s_words =
    [
        "the", "build", "is", "back", "see", "`dotnet test`", "for", "details", "and", "thanks", "to", "everyone", "who", "looked", "into", "it",
        "café", "meeting", "at", "noon", "<:party:750000000000000000>", "release", "notes", "are", "here:", "https://example.com/notes/2026", "it's", "\"fine\"", "now", "🎉",
    ];

    private static readonly PageCache s_channel = new(InChannel, static (start, count) => Fixtures.List(start, count, ChannelMessage));

    private static readonly PageCache s_search = new(SearchHits, static (start, count) => Fixtures.Utf8(
        $$"""{"doing_deep_historical_index":false,"total_results":{{SearchHits}},"messages":[{{Fixtures.Join(start, count, static i => $"[{SearchHit(i)}]")}}]}"""));

    /// <summary>The answer to sending or editing a message.</summary>
    public static byte[] One { get; } = Fixtures.Utf8(ChannelMessage(0));

    /// <summary>One page of the channel, newest message first.</summary>
    /// <param name="before">Only messages with an ID before this one; 0 for the newest.</param>
    /// <param name="limit">How many messages to give at most.</param>
    /// <returns>The page's bytes.</returns>
    public static byte[] Page(ulong before, int limit)
        => s_channel.Get(before is 0 or > Fixtures.MessageId ? 0 : (int)Math.Min((Fixtures.MessageId - before) / Step + 1, InChannel), limit);

    /// <summary>One page of the server-wide search.</summary>
    /// <param name="offset">How many hits to skip.</param>
    /// <param name="limit">How many hits to give at most.</param>
    /// <returns>The page's bytes.</returns>
    public static byte[] SearchPage(int offset, int limit) => s_search.Get(offset, limit);

    /// <summary>The ID of a search hit by its number.</summary>
    /// <param name="i">The hit's number, below <see cref="SearchHits"/>.</param>
    /// <returns>The ID.</returns>
    public static ulong HitId(int i) => Fixtures.MessageId - ((ulong)i * Step * 7);

    /// <summary>Whether a message of the channel has the word <see cref="Searched"/>.</summary>
    /// <param name="i">The message's number, 0 for the newest.</param>
    /// <returns>True for about 1 message in 3.</returns>
    public static bool Matches(int i) => Fixtures.Pick(i, 1, 3) == 0;

    /// <summary>Text made of words, with a line break now and then.</summary>
    /// <param name="seed">Chooses the words.</param>
    /// <param name="length">How many characters it has.</param>
    /// <param name="second">The second word, or null for one like the others.</param>
    /// <returns>The text.</returns>
    public static string Text(int seed, int length, string? second = null)
    {
        var text = new StringBuilder(length + 40);
        for (var word = 0; text.Length < length; word++)
        {
            text.Append(word == 1 && second is not null ? second : s_words[Fixtures.Pick(seed, 100 + word, s_words.Length)]).Append(word % 25 == 24 ? '\n' : ' ');
        }

        // Not in the middle of an emoji, which is two characters.
        if (text.Length > length && char.IsLowSurrogate(text[length]))
        {
            text[length - 1] = '.';
        }

        text.Length = length;
        return text.ToString();
    }

    private static string ChannelMessage(int i)
        => Message(i, Fixtures.MessageId - ((ulong)i * Step), Fixtures.ChannelId, Matches(i), inSearch: false);

    /// <summary>A hit: like a message, but from any channel and without reactions, which Discord leaves out of a search.</summary>
    private static string SearchHit(int i)
        => Message(InChannel + i, HitId(i), ChannelFixtures.Id(ChannelFixtures.Categories + Fixtures.Pick(i, 20, ChannelFixtures.Total - ChannelFixtures.Categories)), matches: true, inSearch: true);

    private static string Message(int seed, ulong id, ulong channel, bool matches, bool inSearch, bool repliedTo = false)
    {
        // No word is longer than 40 characters, so a text of 50 holds its second word whole.
        var length = Math.Max(matches ? 50 : 2, Fixtures.Pick(seed, 2, 100) switch
        {
            < 60 => 2 + Fixtures.Pick(seed, 3, 118),
            < 85 => 120 + Fixtures.Pick(seed, 3, 380),
            < 95 => 500 + Fixtures.Pick(seed, 3, 1_000),
            < 98 => 1_500 + Fixtures.Pick(seed, 3, 500),
            _ => MaxLength,
        });
        var reply = !repliedTo && Fixtures.Pick(seed, 4, 5) == 0;
        var mentions = Fixtures.Pick(seed, 5, 6) == 0 ? 1 + Fixtures.Pick(seed, 6, 3) : 0;
        var embeds = Fixtures.Pick(seed, 7, 10) == 0 ? 1 + Fixtures.Pick(seed, 8, 2) : 0;
        var files = Fixtures.Pick(seed, 9, 5) == 0 ? 1 + Fixtures.Pick(seed, 10, 3) : 0;
        var reactions = !inSearch && !repliedTo && Fixtures.Pick(seed, 11, 5) == 0 ? 1 + Fixtures.Pick(seed, 12, 8) : 0;
        var sent = DateTimeOffset.FromUnixTimeMilliseconds((long)(id >> 22) + 1420070400000).ToString("yyyy-MM-dd'T'HH:mm:ss.ffffffzzz", CultureInfo.InvariantCulture);

        var json = new StringBuilder(2_048)
            .Append(CultureInfo.InvariantCulture, $$"""{"type":{{(reply ? 19 : 0)}},"content":{{Fixtures.Json(Text(seed, length, matches ? Searched : null))}},"mentions":[{{Fixtures.Join(0, mentions, k => MemberFixtures.User(Author(seed + k + 1)))}}],"mention_roles":[{{(seed % 20 == 3 ? $"\"{RoleFixtures.Scanned}\"" : string.Empty)}}]""")
            .Append(CultureInfo.InvariantCulture, $$""","attachments":[{{Fixtures.Join(0, files, k => File(seed, k))}}],"embeds":[{{Fixtures.Join(0, embeds, k => Embed(seed + k))}}],"timestamp":"{{sent}}","edited_timestamp":null,"flags":0,"components":[]""")
            .Append(CultureInfo.InvariantCulture, $$""","id":"{{id}}","channel_id":"{{channel}}","author":{{MemberFixtures.User(Author(seed))}},"pinned":false,"mention_everyone":false,"tts":false""");
        if (reactions > 0)
        {
            json.Append(CultureInfo.InvariantCulture, $$""","reactions":[{{Fixtures.Join(0, reactions, k => Reaction(seed, k))}}]""");
        }

        if (reply)
        {
            var target = id - (Step * (ulong)(1 + Fixtures.Pick(seed, 13, 40)));
            json.Append(CultureInfo.InvariantCulture, $$""","message_reference":{"type":0,"channel_id":"{{channel}}","message_id":"{{target}}","guild_id":"{{Fixtures.GuildId}}"},"referenced_message":{{Message(seed + 500_000, target, channel, matches: false, inSearch, repliedTo: true)}}""");
        }

        return json.Append('}').ToString();
    }

    /// <summary>The member who wrote a message: one of <see cref="Authors"/>, spread over the whole member list.</summary>
    private static int Author(int seed) => Fixtures.Pick(seed, 14, Authors) * (MemberFixtures.Total / Authors);

    private static string File(int seed, int k)
    {
        var url = $"attachments/{Fixtures.ChannelId}/{780000000000000000 + ((ulong)seed * 10) + (ulong)k}/photo_{seed}_{k}.png?ex=6950c1d2&is=694f7052&hm={Fixtures.Hash(seed)}{Fixtures.Hash(k)}&";
        return $$"""{"id":"{{780000000000000000 + ((ulong)seed * 10) + (ulong)k}}","filename":"photo_{{seed}}_{{k}}.png","size":{{2_000 + Fixtures.Pick(seed, 30 + k, 4_000_000)}},"url":"https://cdn.example/{{url}}","proxy_url":"https://media.example/{{url}}","width":1920,"height":1080,"content_type":"image/png"}""";
    }

    private static string Embed(int seed)
        => $$"""{"type":"rich","url":"https://example.com/posts/{{seed}}","title":"Post number {{seed}}","description":{{Fixtures.Json(Text(seed, 40 + Fixtures.Pick(seed, 15, 400)))}},"author":{"name":"Example News","url":"https://example.com"}"""
            + $$""","fields":[{{Fixtures.Join(0, Fixtures.Pick(seed, 16, 4), static k => $$"""{"name":"Field {{k}}","value":"Value number {{k}}","inline":true}""")}}],"thumbnail":{"url":"https://example.com/thumb.png","proxy_url":"https://media.example/thumb.png","width":400,"height":300},"footer":{"text":"example.com"},"color":5814783}""";

    private static string Reaction(int seed, int k)
    {
        var count = 1 + Fixtures.Pick(seed, 50 + k, 30);
        var emoji = k % 2 == 0 ? $$"""{"id":null,"name":"{{char.ConvertFromUtf32(0x1F600 + k)}}"}""" : $$"""{"id":"{{750000000000000000 + ((ulong)k * 1_000_003)}}","name":"emoji_{{k}}"}""";
        return $$"""{"emoji":{{emoji}},"count":{{count}},"count_details":{"burst":0,"normal":{{count}}},"burst_colors":[],"me_burst":false,"burst_me":false,"me":false,"burst_count":0}""";
    }
}
