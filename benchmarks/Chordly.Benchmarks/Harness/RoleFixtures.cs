namespace Chordly.Benchmarks.Harness;

/// <summary>The canned server's 150 roles, <c>@everyone</c> included.</summary>
internal static class RoleFixtures
{
    public const int Total = 150;

    /// <summary>The role that 1 member in 50 has. Number 1, just above <c>@everyone</c>.</summary>
    public const ulong Scanned = 700000000000000000;

    public static byte[] All { get; } = Fixtures.List(0, Total, Role);

    /// <summary>How many members have each role, as Discord counts them: without <c>@everyone</c>.</summary>
    public static byte[] MemberCounts { get; } = Fixtures.Utf8($"{{{Counts()}}}");

    /// <summary>The ID of a role by its number; number 0 is <c>@everyone</c>, whose ID is the server's.</summary>
    /// <param name="i">The role's number, below <see cref="Total"/>.</param>
    /// <returns>The ID.</returns>
    public static ulong Id(int i) => i == 0 ? Fixtures.GuildId : Scanned + ((ulong)(i - 1) * 1_000_000_007);

    private static string Role(int i)
    {
        var name = i switch { 0 => "@everyone", 1 => "Event crew", _ => $"{(i % 3 == 0 ? "Team" : i % 3 == 1 ? "Level" : "Fan of")} {i}" };
        var color = i % 4 == 0 ? 0 : Fixtures.Pick(i, 1, 0xFFFFFF) + 1;
        var second = i % 25 == 1 ? $"{Fixtures.Pick(i, 2, 0xFFFFFF) + 1}" : "null";
        var permissions = i == 0 ? 1071698660929UL : (1UL << Fixtures.Pick(i, 3, 50)) | (1UL << Fixtures.Pick(i, 4, 50)) | 0x400;
        return $$"""{"id":"{{Id(i)}}","name":"{{name}}","description":null,"permissions":"{{permissions}}","position":{{i}},"color":{{color}},"colors":{"primary_color":{{color}},"secondary_color":{{second}},"tertiary_color":null}"""
            + $$""","hoist":{{(i % 10 == 9 ? "true" : "false")}},"managed":false,"mentionable":{{(i % 5 == 0 ? "true" : "false")}},"icon":null,"unicode_emoji":null,"flags":0}""";
    }

    private static string Counts()
    {
        var counts = new int[Total];
        for (var member = 0; member < MemberFixtures.Total; member++)
        {
            foreach (var role in MemberFixtures.Roles(member))
            {
                counts[role]++;
            }
        }

        return Fixtures.Join(1, Total - 1, i => $"\"{Id(i)}\":{counts[i]}");
    }
}
