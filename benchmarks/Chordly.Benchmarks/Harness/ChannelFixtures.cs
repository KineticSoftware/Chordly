namespace Chordly.Benchmarks.Harness;

/// <summary>
/// The canned server's 500 channels, the most Discord allows: 20 categories, and 480 others of every type, most of them in a
/// category. Each has up to 20 permission overwrites, for roles and for members.
/// </summary>
internal static class ChannelFixtures
{
    public const int Total = 500;
    public const int Categories = 20;
    public const int MaxOverwrites = 20;

    /// <summary>The number of the channel with the ID <see cref="Fixtures.ChannelId"/>, the text channel the scenarios use.</summary>
    private const int General = Categories;

    public static byte[] All { get; } = Fixtures.List(0, Total, Channel);

    /// <summary>The same channel as in <see cref="All"/>, with the most overwrites.</summary>
    public static byte[] One { get; } = Fixtures.Utf8(Channel(General));

    /// <summary>The ID of a channel by its number; the categories come first.</summary>
    /// <param name="i">The channel's number, below <see cref="Total"/>.</param>
    /// <returns>The ID.</returns>
    public static ulong Id(int i) => i == General ? Fixtures.ChannelId : 800000000000000000 + ((ulong)i * 1_000_000_007);

    private static string Channel(int i)
    {
        var type = i switch
        {
            < Categories => 4,
            General => 0,
            _ => Fixtures.Pick(i, 1, 100) switch { < 62 => 0, < 82 => 2, < 87 => 5, < 90 => 13, < 97 => 15, _ => 16 },
        };

        // Discord allows 50 channels in a category; here 460 channels share 20 of them.
        var parent = type == 4 || i >= Total - 20 ? "null" : $"\"{Id(i % Categories)}\"";
        var name = type switch { 4 => $"Category {i}", 2 or 13 => $"Voice {i}", _ => i == General ? "general" : $"channel-{i}" };
        return $$"""{"id":"{{Id(i)}}","type":{{type}},"last_message_id":"{{Fixtures.MessageId - (ulong)i}}","flags":0,"guild_id":"{{Fixtures.GuildId}}","name":"{{name}}","parent_id":{{parent}},"position":{{Total - i}}"""
            + $$""","permission_overwrites":[{{Fixtures.Join(0, i == General ? MaxOverwrites : Fixtures.Pick(i, 2, MaxOverwrites + 1), k => Overwrite(i, k))}}],"nsfw":false,"rate_limit_per_user":{{(i % 7 == 0 ? 5 : 0)}}{{OfType(type, i)}}}""";
    }

    /// <summary>The fields only some types of channel have.</summary>
    private static string OfType(int type, int i)
    {
        var topic = i % 4 == 0 ? "null" : Fixtures.Json(MessageFixtures.Text(i, 20 + Fixtures.Pick(i, 3, 180)));
        return type switch
        {
            4 => string.Empty,
            2 => ""","bitrate":128000,"user_limit":0,"rtc_region":null""",
            13 => $$""","bitrate":64000,"user_limit":1000,"rtc_region":null,"topic":{{topic}}""",
            15 or 16 => $$""","topic":{{topic}},"default_auto_archive_duration":4320,"default_thread_rate_limit_per_user":0,"default_sort_order":0,"default_forum_layout":0,"default_reaction_emoji":{"emoji_id":null,"emoji_name":"\u2705"},"available_tags":[{{Fixtures.Join(0, Fixtures.Pick(i, 4, 20), k => $$"""{"id":"{{770000000000000000 + ((ulong)i * 100) + (ulong)k}}","name":"tag {{k}}","moderated":false,"emoji_id":null,"emoji_name":null}""")}}]""",
            _ => $$""","topic":{{topic}},"default_auto_archive_duration":1440,"default_thread_rate_limit_per_user":0""",
        };
    }

    /// <summary>One overwrite: the first is for <c>@everyone</c>, then two for roles to one for a member.</summary>
    private static string Overwrite(int channel, int k)
    {
        var member = k % 3 == 2;
        var id = member ? MemberFixtures.Id((channel * 97) + k) : k == 0 ? Fixtures.GuildId : RoleFixtures.Id(1 + (((channel * 11) + k) % (RoleFixtures.Total - 1)));
        var allow = (1UL << Fixtures.Pick(channel, 10 + k, 24)) | (k == 0 ? 0 : 0x400UL);
        var deny = (k == 0 ? 0x400UL : 1UL << Fixtures.Pick(channel, 40 + k, 24)) & ~allow;
        return $$"""{"id":"{{id}}","type":{{(member ? 1 : 0)}},"allow":"{{allow}}","deny":"{{deny}}"}""";
    }
}
