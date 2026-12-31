using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace Chordly.Tests.Live;

/// <summary>
/// The two bots the live run uses besides the test bot. The member bot is in the test server with no role, and the run can act as
/// it. The ban target is in no server, so banning it touches nobody.
/// </summary>
/// <param name="MemberToken">The member bot's token, or null when it is not set.</param>
/// <param name="BanTarget">User ID of the ban target, or null when it is not set.</param>
internal sealed record LiveAccounts(string? MemberToken, string? BanTarget)
{
    /// <summary>Holds the member bot's token.</summary>
    public const string MemberVariable = "CHORDLY_LIVE_MEMBER_TOKEN";

    /// <summary>Holds the ban target's user ID.</summary>
    public const string BanVariable = "CHORDLY_LIVE_BAN_USER_ID";

    private static readonly Lazy<LiveAccounts> s_current = new(() => Read(Environment.GetEnvironmentVariable));

    /// <summary>The bots that the environment of this run names.</summary>
    public static LiveAccounts Current => s_current.Value;

    /// <summary>The member bot's user ID, which is the first part of its token, or null.</summary>
    public string? Member { get; } = IdOf(MemberToken);

    /// <summary>Reads both variables. A value that cannot be what it should be counts as not set.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The bots.</returns>
    public static LiveAccounts Read(Func<string, string?> environment)
    {
        var token = environment(MemberVariable)?.Trim();
        var target = environment(BanVariable)?.Trim();
        return new LiveAccounts(IdOf(token) is null ? null : token, IsId(target) ? target : null);
    }

    /// <summary>Why the bots must not be used, or null. No account may be another one, or a step could remove the wrong bot.</summary>
    /// <param name="bots">User IDs of the test bots, that of the run and any others that are set.</param>
    /// <returns>What is wrong, without any ID, or null.</returns>
    public string? Problem(params string[] bots)
        => Member is not null && bots.Contains(Member) ? $"{MemberVariable} is the token of a test bot; it must be another bot's."
            : BanTarget is not null && (bots.Contains(BanTarget) || BanTarget == Member) ? $"{BanVariable} is the ID of a bot that is in the test server; it must be one that is in no server."
            : null;

    /// <summary>A note without the bots' IDs or the token, because the report is public.</summary>
    /// <param name="note">What Discord or the run said.</param>
    /// <returns>The note to keep.</returns>
    public string Hide(string note)
    {
        note = Replace(note, MemberToken, "(token)");
        note = Replace(note, Member, "(the member bot)");
        return Replace(note, BanTarget, "(the ban target)");

        static string Replace(string note, string? secret, string name)
            => secret is null ? note : note.Replace(secret, name, StringComparison.Ordinal);
    }

    /// <summary>The user ID in a bot token: its first part, in Base64.</summary>
    /// <param name="token">The token.</param>
    /// <returns>The ID, or null when this is not a bot token.</returns>
    internal static string? IdOf(string? token)
    {
        if (token?.Split('.') is not [var first, _, _] || !Base64Url.IsValid(first))
        {
            return null;
        }

        var id = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(first));
        return IsId(id) ? id : null;
    }

    private static bool IsId(string? text)
        => text is { Length: >= 15 and <= 20 } && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _);
}
