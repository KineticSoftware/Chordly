namespace Chordly.Benchmarks.Harness;

/// <summary>The canned server's 100,000 members, in order of ID as Discord lists them.</summary>
internal static class MemberFixtures
{
    public const int Total = 100_000;

    /// <summary>The most roles one member has.</summary>
    public const int MaxRoles = 30;

    // Members joined Discord years apart, so their IDs spread over a wide range.
    private const ulong FirstId = 200000000000000000;
    private const ulong Step = 5_000_000_000_003;

    private static readonly string[] s_names = ["ash", "robin", "sam", "casey", "river", "morgan", "nightingale", "marmalade", "quill", "juniper", "thunderstorm", "wren"];

    private static readonly PageCache s_pages = new(Total, static (start, count) => Fixtures.List(start, count, Member));

    /// <summary>One page of the member list.</summary>
    /// <param name="after">Only members with an ID after this one; 0 for the start of the list.</param>
    /// <param name="limit">How many members to give at most.</param>
    /// <returns>The page's bytes.</returns>
    public static byte[] Page(ulong after, int limit) => s_pages.Get(after < FirstId ? 0 : (int)Math.Min((after - FirstId) / Step + 1, Total), limit);

    /// <summary>The account of a member, as Discord puts it into members, messages and mentions.</summary>
    /// <param name="i">The member's number, below <see cref="Total"/>.</param>
    /// <returns>The JSON of the user.</returns>
    public static string User(int i)
        => $$"""{"id":"{{Id(i)}}","username":"{{Name(i)}}{{i}}","avatar":{{Picture(i)}},"discriminator":"0","public_flags":{{(i % 9 == 0 ? 64 : 0)}},"flags":{{(i % 9 == 0 ? 64 : 0)}},"bot":{{(i % 500 == 0 ? "true" : "false")}},"banner":null,"accent_color":null"""
            + $$""","global_name":{{(i % 6 == 0 ? "null" : $"\"{Name(i)} {i}\"")}},"avatar_decoration_data":null,"collectibles":null,"primary_guild":null}""";

    public static ulong Id(int i) => FirstId + ((ulong)i * Step);

    /// <summary>
    /// The numbers of a member's roles: none for 1 member in 10, up to <see cref="MaxRoles"/>, about 8 on average, and
    /// <see cref="RoleFixtures.Scanned"/> for 1 member in 50.
    /// </summary>
    /// <param name="i">The member's number, below <see cref="Total"/>.</param>
    /// <returns>The numbers, each one once.</returns>
    public static IEnumerable<int> Roles(int i)
    {
        var count = Fixtures.Pick(i, 1, 100) switch
        {
            < 10 => 0,
            < 60 => 1 + Fixtures.Pick(i, 2, 8),
            < 90 => 8 + Fixtures.Pick(i, 2, 8),
            _ => 16 + Fixtures.Pick(i, 2, MaxRoles - 15),
        };

        var scanned = i % 50 == 25;
        if (scanned)
        {
            yield return 1;
        }

        // Steps through the roles from number 2 on. Their count, 148, has no factor in common with 7, so none comes twice.
        const int Others = RoleFixtures.Total - 2;
        var first = Fixtures.Pick(i, 3, Others);
        for (var k = scanned ? 1 : 0; k < count; k++)
        {
            yield return 2 + ((first + (k * 7)) % Others);
        }
    }

    private static string Member(int i)
    {
        var nick = i % 3 == 0 ? $"\"{Name(i + 5)} the {Name(i + 11)}\"" : "null";
        var boosting = i % 800 == 3 ? "\"2026-06-01T00:00:00.000000+00:00\"" : "null";
        return $$"""{"avatar":null,"banner":null,"communication_disabled_until":null,"flags":0,"joined_at":"2026-{{1 + (i % 12):00}}-{{1 + (i % 28):00}}T{{i % 24:00}}:{{i % 60:00}}:00.{{i:000000}}+00:00","nick":{{nick}},"pending":false,"premium_since":{{boosting}}"""
            + $$""","roles":[{{string.Join(',', Roles(i).Select(static r => $"\"{RoleFixtures.Id(r)}\""))}}],"unusual_dm_activity_until":null,"collectibles":null,"user":{{User(i)}},"mute":false,"deaf":false}""";
    }

    private static string Picture(int i) => i % 5 == 0 ? "null" : $"\"{Fixtures.Hash(i)}\"";

    private static string Name(int i) => s_names[Fixtures.Pick(i, 4, s_names.Length)];
}
